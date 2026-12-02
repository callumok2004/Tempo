using System.Text;

namespace Tempo.Protocol.Protobuf;

public ref struct ProtoReader(ReadOnlySpan<byte> data)
{
	private readonly ReadOnlySpan<byte> _data = data;
	private int _position;
	private int _wireType;
	private ulong _varint;
	private ReadOnlySpan<byte> _bytes;

	public int Field { get; private set; }

	public readonly ulong Varint => _varint;

	public readonly ReadOnlySpan<byte> Bytes => _bytes;

	public readonly string String => Encoding.UTF8.GetString(_bytes);

	public readonly ProtoReader Message => new(_bytes);

	public bool Next() {
		if (_position >= _data.Length) return false;

		ulong tag = ReadVarint();
		Field = (int)(tag >> 3);
		_wireType = (int)(tag & 7);

		switch (_wireType) {
			case 0:
				_varint = ReadVarint();
				break;
			case 1:
				_position += 8;
				break;
			case 2:
				int length = (int)ReadVarint();
				_bytes = _data.Slice(_position, length);
				_position += length;
				break;
			case 5:
				_position += 4;
				break;
			default:
				throw new InvalidDataException($"Unsupported protobuf wire type {_wireType}.");
		}

		return true;
	}

	public bool Find(int field) {
		while (Next()) {
			if (Field == field) return true;
		}

		return false;
	}

	private ulong ReadVarint() {
		ulong result = 0;
		int shift = 0;

		while (true) {
			byte current = _data[_position++];
			result |= (ulong)(current & 0x7F) << shift;

			if (current < 0x80) return result;

			shift += 7;
		}
	}
}
