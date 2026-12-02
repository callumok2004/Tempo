using System.Buffers;
using System.Text;

namespace Tempo.Protocol.Protobuf;

public sealed class ProtoWriter
{
	private readonly ArrayBufferWriter<byte> _buffer = new(256);

	public ReadOnlySpan<byte> Written => _buffer.WrittenSpan;

	public ProtoWriter Varint(int field, ulong value) {
		Tag(field, 0);
		WriteVarint(value);
		return this;
	}

	public ProtoWriter Bytes(int field, ReadOnlySpan<byte> value) {
		Tag(field, 2);
		WriteVarint((ulong)value.Length);
		_buffer.Write(value);
		return this;
	}

	public ProtoWriter String(int field, ReadOnlySpan<char> value) {
		int length = Encoding.UTF8.GetByteCount(value);
		Tag(field, 2);
		WriteVarint((ulong)length);
		Span<byte> destination = _buffer.GetSpan(length);
		Encoding.UTF8.GetBytes(value, destination);
		_buffer.Advance(length);
		return this;
	}

	public ProtoWriter Message(int field, ProtoWriter message) => Bytes(field, message.Written);

	private void Tag(int field, int wireType) => WriteVarint((ulong)((field << 3) | wireType));

	private void WriteVarint(ulong value) {
		Span<byte> span = _buffer.GetSpan(10);
		int count = 0;

		while (value >= 0x80) {
			span[count++] = (byte)(value | 0x80);
			value >>= 7;
		}

		span[count++] = (byte)value;
		_buffer.Advance(count);
	}
}
