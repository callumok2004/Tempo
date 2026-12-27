using System.Runtime.InteropServices;

namespace Tempo.Voice.Speech;

internal sealed unsafe class Recognizer : IDisposable
{
	private const int ChunkFrames = 45;
	private const int ChunkStep = 32;
	private const int ChunkResults = 8;
	private const int Features = 320;
	private const int Context = 2;
	private const int Remembered = 64;
	private const int FramesPerResult = 4;
	private const int EmptyResults = 4;

	private readonly Onnx _onnx = new();
	private readonly Lexicon _lexicon;
	private readonly BeamSearch _search;
	private readonly Filterbank _filterbank = new();

	private readonly List<nint> _memory = [];
	private readonly List<nint> _tensors = [];
	private readonly List<nint> _names = [];
	private readonly (int, int)[] _contexts = new (int, int)[Remembered];

	private nint _encoder;
	private nint _decoder;
	private nint _joiner;

	private nint[] _encoderInputs = [];
	private nint[] _encoderOutputs = [];
	private nint[] _encoderInputNames = [];
	private nint[] _encoderOutputNames = [];
	private readonly nint[] _decoderNames;
	private readonly nint[] _decoderTensors;
	private readonly nint[] _joinerNames;
	private readonly nint[] _joinerTensors;
	private readonly List<(nint Data, int Bytes)> _state = [];

	private readonly float* _chunk;
	private readonly float* _encoded;
	private readonly long* _context;
	private readonly float* _decoded;
	private readonly float* _known;
	private readonly float* _heard;
	private readonly float* _spoken;
	private readonly float* _scores;
	private int _frames;
	private int _empty;

	private Recognizer(string encoder, string decoder, string joiner, string tokens) {
		try {
			_contexts.AsSpan().Fill((int.MinValue, int.MinValue));
			_lexicon = new Lexicon(tokens);
			_search = new BeamSearch(_lexicon);
			_encoder = _onnx.Open(encoder);
			_decoder = _onnx.Open(decoder);
			_joiner = _onnx.Open(joiner);

			_chunk = Allocate<float>(ChunkFrames * Filterbank.Bands);
			_encoded = Allocate<float>(ChunkResults * Features);
			_context = Allocate<long>(Context);
			_decoded = Allocate<float>(Features);
			_known = Allocate<float>(Remembered * Features);
			_heard = Allocate<float>(BeamSearch.Width * Features);
			_spoken = Allocate<float>(BeamSearch.Width * Features);
			_scores = Allocate<float>(BeamSearch.Width * _lexicon.Count);

			LinkEncoder();
			_decoderNames = [Name("y"), Name("decoder_out")];
			_decoderTensors = [Tensor(_context, [1, Context], Onnx.Long), Tensor(_decoded, [1, Features], Onnx.Float)];
			_joinerNames = [Name("encoder_out"), Name("decoder_out"), Name("logit")];
			_joinerTensors = new nint[BeamSearch.Width * _joinerNames.Length];

			for (int i = 0; i < BeamSearch.Width; i++) {
				_joinerTensors[i * 3] = Tensor(_heard, [i + 1, Features], Onnx.Float);
				_joinerTensors[(i * 3) + 1] = Tensor(_spoken, [i + 1, Features], Onnx.Float);
				_joinerTensors[(i * 3) + 2] = Tensor(_scores, [i + 1, _lexicon.Count], Onnx.Float);
			}
		}
		catch {
			Dispose();
			throw;
		}
	}

	public static Recognizer? Load() {
		string folder = Path.Combine(AppContext.BaseDirectory, "Voice");
		string[] files = [Path.Combine(folder, "encoder.onnx"), Path.Combine(folder, "decoder.onnx"), Path.Combine(folder, "joiner.onnx"), Path.Combine(folder, "tokens.txt")];

		return Array.TrueForAll(files, File.Exists) ? new Recognizer(files[0], files[1], files[2], files[3]) : null;
	}

	public ReadOnlySpan<char> Text => _search.Text;

	private T* Allocate<T>(int count) where T : unmanaged {
		void* data = NativeMemory.AllocZeroed((nuint)count, (nuint)sizeof(T));
		_memory.Add((nint)data);
		return (T*)data;
	}

	private nint Name(string text) {
		nint name = Marshal.StringToCoTaskMemUTF8(text);
		_names.Add(name);
		return name;
	}

	private nint Tensor(void* data, ReadOnlySpan<long> shape, int type) {
		long bytes = type == Onnx.Long ? sizeof(long) : sizeof(float);

		foreach (long size in shape) bytes *= size;

		nint tensor = _onnx.CreateTensor(data, (nuint)bytes, shape, type);
		_tensors.Add(tensor);
		return tensor;
	}

	private void LinkEncoder() {
		int count = _onnx.CountInputs(_encoder);
		_encoderInputs = new nint[count];
		_encoderOutputs = new nint[count];
		_encoderInputNames = new nint[count];
		_encoderOutputNames = new nint[count];

		_encoderInputs[0] = Tensor(_chunk, [1, ChunkFrames, Filterbank.Bands], Onnx.Float);
		_encoderOutputs[0] = Tensor(_encoded, [1, ChunkResults, Features], Onnx.Float);
		_encoderInputNames[0] = Name("x");
		_encoderOutputNames[0] = Name("encoder_out");

		for (int i = 1; i < count; i++) {
			string name = _onnx.GetInputName(_encoder, i);
			long[] shape = _onnx.GetInputShape(_encoder, i, out int type);
			int bytes = type == Onnx.Long ? sizeof(long) : sizeof(float);

			foreach (long size in shape) bytes *= (int)size;

			byte* before = Allocate<byte>(bytes);
			byte* after = Allocate<byte>(bytes);
			_state.Add(((nint)before, bytes));
			_state.Add(((nint)after, bytes));
			_encoderInputs[i] = Tensor(before, shape, type);
			_encoderOutputs[i] = Tensor(after, shape, type);
			_encoderInputNames[i] = Name(name);
			_encoderOutputNames[i] = Name($"new_{name}");
		}
	}

	public bool Accept(ReadOnlySpan<float> samples) {
		bool decoded = false;

		while (samples.Length > 0) {
			ReadOnlySpan<float> next = samples[..Math.Min(samples.Length, _filterbank.Free)];
			samples = samples[next.Length..];
			_filterbank.Accept(next);

			while (_filterbank.Read(new Span<float>(_chunk + (_frames * Filterbank.Bands), Filterbank.Bands))) {
				if (++_frames < ChunkFrames) continue;

				Decode();
				decoded = true;
				_frames = ChunkFrames - ChunkStep;
				new Span<float>(_chunk + (ChunkStep * Filterbank.Bands), _frames * Filterbank.Bands).CopyTo(new Span<float>(_chunk, _frames * Filterbank.Bands));
			}
		}

		return decoded && _search.Read();
	}

	private void Decode() {
		_onnx.Run(_encoder, _encoderInputNames, _encoderInputs, _encoderOutputNames, _encoderOutputs);

		for (int i = 1; i < _encoderInputs.Length; i++) (_encoderInputs[i], _encoderOutputs[i]) = (_encoderOutputs[i], _encoderInputs[i]);

		for (int i = 0; i < ChunkResults; i++) {
			ReadOnlySpan<float> bands = new(_chunk + ((i + 1) * FramesPerResult * Filterbank.Bands), FramesPerResult * Filterbank.Bands);
			_empty = bands.ContainsAnyExcept(Filterbank.Empty) ? 0 : _empty + 1;

			if (_empty > EmptyResults) continue;

			ReadOnlySpan<float> encoded = new(_encoded + (i * Features), Features);
			int count = _search.Count;

			for (int j = 0; j < count; j++) {
				encoded.CopyTo(new Span<float>(_heard + (j * Features), Features));
				Recall(_search.GetContext(j)).CopyTo(new Span<float>(_spoken + (j * Features), Features));
			}

			ReadOnlySpan<nint> tensors = _joinerTensors.AsSpan((count - 1) * 3, 3);
			_onnx.Run(_joiner, _joinerNames.AsSpan(0, 2), tensors[..2], _joinerNames.AsSpan(2), tensors[2..]);
			_search.Advance(new ReadOnlySpan<float>(_scores, count * _lexicon.Count));
		}
	}

	private ReadOnlySpan<float> Recall((int Before, int Last) context) {
		int slot = (int)((uint)((context.Before * 31) + context.Last + 31) % Remembered);
		Span<float> known = new(_known + (slot * Features), Features);

		if (_contexts[slot] == context) return known;

		_context[0] = context.Before;
		_context[1] = context.Last;
		_onnx.Run(_decoder, _decoderNames.AsSpan(0, 1), _decoderTensors.AsSpan(0, 1), _decoderNames.AsSpan(1), _decoderTensors.AsSpan(1));
		new ReadOnlySpan<float>(_decoded, Features).CopyTo(known);
		_contexts[slot] = context;
		return known;
	}

	public void Reset() {
		foreach ((nint data, int bytes) in _state) new Span<byte>((void*)data, bytes).Clear();

		_filterbank.Reset();
		_search.Reset();
		_frames = 0;
		_empty = 0;
	}

	public void Dispose() {
		foreach (ref nint tensor in CollectionsMarshal.AsSpan(_tensors)) _onnx.CloseTensor(ref tensor);

		foreach (nint name in _names) Marshal.FreeCoTaskMem(name);

		foreach (nint memory in _memory) NativeMemory.Free((void*)memory);

		_tensors.Clear();
		_names.Clear();
		_memory.Clear();
		_onnx.CloseSession(ref _joiner);
		_onnx.CloseSession(ref _decoder);
		_onnx.CloseSession(ref _encoder);
		_onnx.Dispose();
	}
}
