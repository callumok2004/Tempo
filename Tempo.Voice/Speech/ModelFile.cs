using System.IO.MemoryMappedFiles;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Tempo.Voice.Speech;

internal readonly unsafe struct Weights(byte* values, float scale, int zero, float* bias)
{
	public readonly byte* Values = values;
	public readonly float Scale = scale;
	public readonly int Zero = zero;
	public readonly float* Bias = bias;
}

[InterpolatedStringHandler]
internal struct Name
{
	private const ulong Prime = 1099511628211;

	public ulong Hash { get; private set; } = 14695981039346656037;

	public Name(int literalLength, int formattedCount) { }

	public void AppendLiteral(string text) {
		foreach (char letter in text) Add((byte)letter);
	}

	public void AppendFormatted(string text) => AppendLiteral(text);

	public void AppendFormatted(int number) {
		if (number >= 10) Add((byte)('0' + (number / 10)));

		Add((byte)('0' + (number % 10)));
	}

	public readonly Name With(string ending) {
		Name name = this;
		name.AppendLiteral(ending);
		return name;
	}

	public static ulong Of(ReadOnlySpan<byte> text) {
		Name name = new(0, 0);

		foreach (byte letter in text) name.Add(letter);

		return name.Hash;
	}

	private void Add(byte letter) => Hash = (Hash ^ letter) * Prime;
}

internal sealed unsafe partial class ModelFile : IDisposable
{
	private const int GraphField = 7;
	private const int NodeField = 1;
	private const int TensorField = 5;
	private const int NodeInput = 1;
	private const int NodeOutput = 2;
	private const int NodeName = 3;
	private const int TensorFloats = 4;
	private const int TensorIntegers = 5;
	private const int TensorName = 8;
	private const int TensorBytes = 9;
	private const int CurrentProcess = -1;
	private const int Slots = 4096;

	private readonly MemoryMappedFile _file;
	private readonly MemoryMappedViewAccessor _view;
	private readonly (ulong Name, ulong Value)* _index;

	public ModelFile(string path) {
		_file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
		_view = _file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
		_index = ((ulong, ulong)*)NativeMemory.AllocZeroed(Slots, (nuint)sizeof((ulong, ulong)));
		byte* start = null;
		_view.SafeMemoryMappedViewHandle.AcquirePointer(ref start);
		long length = new FileInfo(path).Length;
		(nint, nint) range = ((nint)start, (nint)length);
		PrefetchVirtualMemory(CurrentProcess, 1, &range, 0);
		Field model = new(start, start + length);

		while (model.Next(out int number, out Field graph))
			if (number == GraphField) ReadGraph(graph);
	}

	private void ReadGraph(Field graph) {
		while (graph.Next(out int number, out Field item)) {
			if (number == TensorField) ReadTensor(item);
			else if (number == NodeField) ReadNode(item);
		}
	}

	private void ReadTensor(Field tensor) {
		ulong name = 0;
		byte* data = null;

		while (tensor.Next(out int number, out Field value)) {
			if (number == TensorName) name = Name.Of(value.Bytes);
			else if (number is TensorFloats or TensorIntegers or TensorBytes) data = value.Start;
		}

		if (data is not null) Set(name, (ulong)data);
	}

	private void ReadNode(Field node) {
		Span<Field> inputs = stackalloc Field[4];
		int count = 0;

		while (node.Next(out int number, out Field value)) {
			if (number == NodeInput && count < inputs.Length) inputs[count++] = value;
			else if (number == NodeOutput && value.Bytes.EndsWith("_bias_reshape_output"u8)) Set(Name.Of(value.Bytes), Name.Of(inputs[0].Bytes));
			else if (number == NodeName && value.Bytes.EndsWith("_quant_scales_mul"u8)) Set(Name.Of(value.Bytes), Name.Of(inputs[1].Bytes));
			else if (number == NodeName && value.Bytes.EndsWith("_quant"u8)) {
				ulong name = Name.Of(value.Bytes);
				Set(name, Name.Of(inputs[1].Bytes));
				Set(~name, Name.Of(inputs[3].Bytes));
			}
		}
	}

	private void Set(ulong name, ulong value) => _index[Seek(name)] = (name, value);

	private int Seek(ulong name) {
		int slot = (int)(name % Slots);

		while (_index[slot].Name != 0 && _index[slot].Name != name) slot = (slot + 1) % Slots;

		return slot;
	}

	private ulong Get(ulong name) => _index[Seek(name)] is var entry && entry.Name == name ? entry.Value : throw new InvalidDataException("The voice model is damaged");

	private void* Follow(ulong name) => (void*)Get(Get(name));

	public float* GetFloats(Name name) => (float*)Get(name.Hash);

	public Weights GetLinear(Name node) => GetWeights(node.With("/MatMul_quant"), null);

	public Weights GetLinear(Name node, Name bias) => GetWeights(node.With("/MatMul_quant"), GetFloats(bias));

	public Weights GetConvolution(Name node) => GetWeights(node.With("/Conv_quant"), (float*)Follow(node.With("/Conv_output_0_bias_reshape_output").Hash));

	private Weights GetWeights(Name operation, float* bias) {
		byte* zero = (byte*)Follow(~operation.Hash);
		return new Weights((byte*)Follow(operation.Hash), *(float*)Follow(operation.With("_scales_mul").Hash), (int)Field.ReadNumber(ref zero), bias);
	}

	public void Dispose() {
		NativeMemory.Free(_index);
		_view.SafeMemoryMappedViewHandle.ReleasePointer();
		_view.Dispose();
		_file.Dispose();
	}

	[LibraryImport("kernel32")]
	private static partial int PrefetchVirtualMemory(nint process, nuint count, void* ranges, uint flags);

	private struct Field(byte* start, byte* end)
	{
		private const int VariableLength = 0;
		private const int EightBytes = 1;
		private const int Block = 2;

		private byte* _at = start;

		public readonly byte* Start => _at;

		public readonly ReadOnlySpan<byte> Bytes => new(_at, (int)(end - _at));

		public bool Next(out int number, out Field value) {
			while (_at < end) {
				ulong tag = ReadNumber(ref _at);
				number = (int)(tag >> 3);

				switch ((int)tag & 7) {
					case Block:
						ulong length = ReadNumber(ref _at);

						if (length > (ulong)(end - _at)) throw new InvalidDataException("The voice model is damaged");

						value = new Field(_at, _at + length);
						_at += length;
						return true;
					case VariableLength:
						ReadNumber(ref _at);
						break;
					case EightBytes:
						_at += sizeof(long);
						break;
					default:
						_at += sizeof(int);
						break;
				}
			}

			number = 0;
			value = default;
			return false;
		}

		public static ulong ReadNumber(ref byte* at) {
			ulong number = 0;

			for (int shift = 0; ; shift += 7) {
				byte next = *at++;
				number |= (ulong)(next & 0x7F) << shift;

				if (next < 0x80) return number;
			}
		}
	}
}
