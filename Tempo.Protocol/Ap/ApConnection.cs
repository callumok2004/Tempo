using System.Buffers;
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;

using Tempo.Protocol.Crypto;
using Tempo.Protocol.Protobuf;

namespace Tempo.Protocol.Ap;

public sealed class ApConnection : IAsyncDisposable
{
	private const ulong ClientVersion = 124200290;

	private static readonly BigInteger Prime = new(Convert.FromHexString("FFFFFFFFFFFFFFFFC90FDAA22168C234C4C6628B80DC1CD129024E088A67CC74020BBEA63B139B22514A08798E3404DDEF9519B3CD3A431B302B0A6DF25F14374FE1356D6D51C245E485B576625E7EC6F44C42E9A63A3620FFFFFFFFFFFFFFFF"), isUnsigned: true, isBigEndian: true);

	private readonly TcpClient _client;
	private readonly NetworkStream _stream;
	private readonly SemaphoreSlim _sendLock = new(1, 1);
	private Shannon _sendCipher = null!;
	private Shannon _receiveCipher = null!;
	private uint _sendNonce;
	private uint _receiveNonce;

	private ApConnection(TcpClient client) {
		_client = client;
		_stream = client.GetStream();
	}

	public static async Task<ApConnection> ConnectAsync(string host, int port, CancellationToken cancellation) {
		TcpClient client = new() { NoDelay = true };

		try {
			await client.ConnectAsync(host, port, cancellation);
			ApConnection connection = new(client);
			await connection.HandshakeAsync(cancellation);
			return connection;
		}
		catch {
			client.Dispose();
			throw;
		}
	}

	private async Task HandshakeAsync(CancellationToken cancellation) {
		byte[] privateBytes = RandomNumberGenerator.GetBytes(95);
		BigInteger privateKey = new(privateBytes, isUnsigned: true, isBigEndian: true);
		byte[] publicKey = ToFixed(BigInteger.ModPow(2, privateKey, Prime), 96);

		ProtoWriter hello = new ProtoWriter()
			.Message(10, new ProtoWriter().Varint(10, 0).Varint(20, 0).Varint(30, 0).Varint(40, ClientVersion))
			.Varint(30, 0)
			.Message(50, new ProtoWriter().Message(10, new ProtoWriter().Bytes(10, publicKey).Varint(20, 1)))
			.Bytes(60, RandomNumberGenerator.GetBytes(16))
			.Bytes(70, [0x1e]);

		ArrayBufferWriter<byte> accumulator = new(1024);

		byte[] helloPacket = new byte[6 + hello.Written.Length];
		helloPacket[0] = 0;
		helloPacket[1] = 4;
		BinaryPrimitives.WriteUInt32BigEndian(helloPacket.AsSpan(2), (uint)helloPacket.Length);
		hello.Written.CopyTo(helloPacket.AsSpan(6));

		await _stream.WriteAsync(helloPacket, cancellation);
		accumulator.Write(helloPacket);

		byte[] sizeBytes = new byte[4];
		await _stream.ReadExactlyAsync(sizeBytes, cancellation);
		int size = (int)BinaryPrimitives.ReadUInt32BigEndian(sizeBytes);
		byte[] response = new byte[size - 4];
		await _stream.ReadExactlyAsync(response, cancellation);

		accumulator.Write(sizeBytes);
		accumulator.Write(response);

		byte[] serverKey = ReadServerKey(response);
		byte[] shared = ToFixed(BigInteger.ModPow(new BigInteger(serverKey, isUnsigned: true, isBigEndian: true), privateKey, Prime), 96);

		byte[] keyData = new byte[100];
		byte[] message = new byte[accumulator.WrittenCount + 1];
		accumulator.WrittenSpan.CopyTo(message);

		for (int i = 1; i <= 5; i++) {
			message[^1] = (byte)i;
			HMACSHA1.HashData(shared, message, keyData.AsSpan((i - 1) * 20, 20));
		}

		byte[] challenge = HMACSHA1.HashData(keyData.AsSpan(0, 20), accumulator.WrittenSpan);

		ProtoWriter plaintext = new ProtoWriter()
			.Message(10, new ProtoWriter().Message(10, new ProtoWriter().Bytes(10, challenge)))
			.Message(20, new ProtoWriter())
			.Message(30, new ProtoWriter());

		byte[] reply = new byte[4 + plaintext.Written.Length];
		BinaryPrimitives.WriteUInt32BigEndian(reply, (uint)reply.Length);
		plaintext.Written.CopyTo(reply.AsSpan(4));
		await _stream.WriteAsync(reply, cancellation);

		_sendCipher = new Shannon(keyData.AsSpan(20, 32));
		_receiveCipher = new Shannon(keyData.AsSpan(52, 32));
	}

	private static byte[] ReadServerKey(ReadOnlySpan<byte> response) {
		ProtoReader reader = new(response);

		while (reader.Next()) {
			if (reader.Field == 20) throw new InvalidOperationException("Spotify requires a client upgrade.");

			if (reader.Field == 30) throw new InvalidOperationException($"Access point refused the handshake ({LoginError(reader.Message)}).");

			if (reader.Field != 10) continue;

			ProtoReader challenge = reader.Message;

			if (!challenge.Find(10)) break;

			ProtoReader union = challenge.Message;

			if (!union.Find(10)) break;

			ProtoReader dh = union.Message;

			if (dh.Find(10)) return dh.Bytes.ToArray();
		}

		throw new InvalidDataException("Access point response had no Diffie-Hellman challenge.");
	}

	private static ulong LoginError(ProtoReader failed) => failed.Find(10) ? failed.Varint : 0;

	private static byte[] ToFixed(BigInteger value, int length) {
		byte[] bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);

		if (bytes.Length == length) return bytes;

		byte[] padded = new byte[length];
		bytes.CopyTo(padded, length - bytes.Length);
		return padded;
	}

	public async Task SendAsync(byte command, ReadOnlyMemory<byte> payload, CancellationToken cancellation) {
		byte[] packet = new byte[3 + payload.Length + 4];
		packet[0] = command;
		BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1), (ushort)payload.Length);
		payload.Span.CopyTo(packet.AsSpan(3));

		await _sendLock.WaitAsync(cancellation);

		try {
			_sendCipher.Nonce(_sendNonce++);
			_sendCipher.Encrypt(packet.AsSpan(0, packet.Length - 4));
			_sendCipher.Finish(packet.AsSpan(packet.Length - 4));
			await _stream.WriteAsync(packet, cancellation);
		}
		finally {
			_sendLock.Release();
		}
	}

	public async Task<(byte Command, byte[] Payload)> ReceiveAsync(CancellationToken cancellation) {
		byte[] header = new byte[3];
		await _stream.ReadExactlyAsync(header, cancellation);

		_receiveCipher.Nonce(_receiveNonce++);
		_receiveCipher.Decrypt(header);

		int length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(1));
		byte[] body = new byte[length + 4];
		await _stream.ReadExactlyAsync(body, cancellation);

		byte[] payload = body[..length];
		_receiveCipher.Decrypt(payload);

		Span<byte> mac = stackalloc byte[4];
		_receiveCipher.Finish(mac);

		if (!mac.SequenceEqual(body.AsSpan(length))) throw new InvalidDataException("Access point packet failed MAC verification.");

		return (header[0], payload);
	}

	public ValueTask DisposeAsync() {
		_client.Dispose();
		_sendLock.Dispose();
		return ValueTask.CompletedTask;
	}
}
