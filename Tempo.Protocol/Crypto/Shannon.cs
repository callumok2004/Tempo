using System.Buffers.Binary;
using System.Numerics;

namespace Tempo.Protocol.Crypto;

public sealed class Shannon
{
	private const int N = 16;
	private const int KeyP = 13;
	private const uint InitKonst = 0x6996c53a;

	private readonly uint[] _r = new uint[N];
	private readonly uint[] _crc = new uint[N];
	private readonly uint[] _initR = new uint[N];
	private uint _konst;
	private uint _sbuf;
	private uint _mbuf;
	private int _nbuf;

	public Shannon(ReadOnlySpan<byte> key) {
		InitState();
		LoadKey(key);
		_konst = _r[0];
		_r.CopyTo(_initR, 0);
		_nbuf = 0;
	}

	public void Nonce(uint nonce) {
		Span<byte> bytes = stackalloc byte[4];
		BinaryPrimitives.WriteUInt32BigEndian(bytes, nonce);

		_initR.CopyTo(_r, 0);
		_konst = InitKonst;
		LoadKey(bytes);
		_konst = _r[0];
		_nbuf = 0;
	}

	public void Encrypt(Span<byte> buffer) {
		for (int i = 0; i < buffer.Length; i++) {
			if (_nbuf == 0) {
				Cycle();
				_mbuf = 0;
				_nbuf = 32;
			}

			int shift = 32 - _nbuf;
			_mbuf ^= (uint)buffer[i] << shift;
			buffer[i] ^= (byte)(_sbuf >> shift);
			_nbuf -= 8;

			if (_nbuf == 0) MacFunc(_mbuf);
		}
	}

	public void Decrypt(Span<byte> buffer) {
		for (int i = 0; i < buffer.Length; i++) {
			if (_nbuf == 0) {
				Cycle();
				_mbuf = 0;
				_nbuf = 32;
			}

			int shift = 32 - _nbuf;
			buffer[i] ^= (byte)(_sbuf >> shift);
			_mbuf ^= (uint)buffer[i] << shift;
			_nbuf -= 8;

			if (_nbuf == 0) MacFunc(_mbuf);
		}
	}

	public void Finish(Span<byte> mac) {
		if (_nbuf != 0) MacFunc(_mbuf);

		Cycle();
		_r[KeyP] ^= InitKonst ^ (uint)(_nbuf << 3);
		_nbuf = 0;

		for (int i = 0; i < N; i++) _r[i] ^= _crc[i];

		Diffuse();

		int offset = 0;

		while (offset < mac.Length) {
			Cycle();

			for (int i = 0; i < 4 && offset < mac.Length; i++) mac[offset++] = (byte)(_sbuf >> (i * 8));
		}
	}

	private static uint Sbox(uint w) {
		w ^= BitOperations.RotateLeft(w, 5) | BitOperations.RotateLeft(w, 7);
		w ^= BitOperations.RotateLeft(w, 19) | BitOperations.RotateLeft(w, 22);
		return w;
	}

	private static uint Sbox2(uint w) {
		w ^= BitOperations.RotateLeft(w, 7) | BitOperations.RotateLeft(w, 22);
		w ^= BitOperations.RotateLeft(w, 5) | BitOperations.RotateLeft(w, 19);
		return w;
	}

	private void Cycle() {
		uint t = _r[12] ^ _r[13] ^ _konst;
		t = Sbox(t) ^ BitOperations.RotateLeft(_r[0], 1);

		for (int i = 1; i < N; i++) _r[i - 1] = _r[i];

		_r[N - 1] = t;
		t = Sbox2(_r[2] ^ _r[15]);
		_r[0] ^= t;
		_sbuf = t ^ _r[8] ^ _r[12];
	}

	private void CrcFunc(uint value) {
		uint t = _crc[0] ^ _crc[2] ^ _crc[15] ^ value;

		for (int i = 1; i < N; i++) _crc[i - 1] = _crc[i];

		_crc[N - 1] = t;
	}

	private void MacFunc(uint value) {
		CrcFunc(value);
		_r[KeyP] ^= value;
	}

	private void InitState() {
		_r[0] = 1;
		_r[1] = 1;

		for (int i = 2; i < N; i++) _r[i] = _r[i - 1] + _r[i - 2];

		_konst = InitKonst;
	}

	private void Diffuse() {
		for (int i = 0; i < N; i++) Cycle();
	}

	private void LoadKey(ReadOnlySpan<byte> key) {
		int whole = key.Length & ~3;

		for (int i = 0; i < whole; i += 4) {
			_r[KeyP] ^= BinaryPrimitives.ReadUInt32LittleEndian(key[i..]);
			Cycle();
		}

		if (whole < key.Length) {
			Span<byte> extra = stackalloc byte[4];
			extra.Clear();
			key[whole..].CopyTo(extra);
			_r[KeyP] ^= BinaryPrimitives.ReadUInt32LittleEndian(extra);
			Cycle();
		}

		_r[KeyP] ^= (uint)key.Length;
		Cycle();

		_r.CopyTo(_crc, 0);
		Diffuse();

		for (int i = 0; i < N; i++) _r[i] ^= _crc[i];
	}
}
