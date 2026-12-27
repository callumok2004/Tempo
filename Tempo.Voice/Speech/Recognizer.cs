using System.Runtime.InteropServices;
using System.Text;

using Tempo.Voice.Audio;

namespace Tempo.Voice.Speech;

internal sealed unsafe class Recognizer : IDisposable
{
	private const int Paths = 4;

	private nint _recognizer;
	private nint _stream;
	private readonly char[] _text = new char[1024];
	private int _length;

	private Recognizer(nint recognizer) {
		_recognizer = recognizer;
		_stream = Sherpa.CreateStream(recognizer);
	}

	public static Recognizer? Load() {
		string folder = Path.Combine(AppContext.BaseDirectory, "Voice");
		string[] files = [Path.Combine(folder, "encoder.onnx"), Path.Combine(folder, "decoder.onnx"), Path.Combine(folder, "joiner.onnx"), Path.Combine(folder, "tokens.txt")];

		if (!Array.TrueForAll(files, File.Exists)) return null;

		Span<nint> paths = stackalloc nint[files.Length];

		for (int i = 0; i < files.Length; i++) paths[i] = Marshal.StringToCoTaskMemUTF8(files[i]);

		try {
			fixed (byte* provider = "cpu"u8, method = "modified_beam_search"u8) {
				Sherpa.RecognizerConfig config = new() { SampleRate = AudioCapture.SampleRate, FeatureSize = 80, DecodingMethod = method, MaxActivePaths = Paths };
				config.Model.Encoder = (byte*)paths[0];
				config.Model.Decoder = (byte*)paths[1];
				config.Model.Joiner = (byte*)paths[2];
				config.Model.Tokens = (byte*)paths[3];
				config.Model.Threads = 1;
				config.Model.Provider = provider;
				nint recognizer = Sherpa.CreateRecognizer(&config);
				return recognizer == 0 ? null : new Recognizer(recognizer);
			}
		}
		finally {
			foreach (nint path in paths) Marshal.FreeCoTaskMem(path);
		}
	}

	public ReadOnlySpan<char> Text => _text.AsSpan(0, _length);

	public bool Accept(ReadOnlySpan<float> samples) {
		fixed (float* data = samples) Sherpa.AcceptWaveform(_stream, AudioCapture.SampleRate, data, samples.Length);

		bool decoded = false;

		while (Sherpa.IsReady(_recognizer, _stream) != 0) {
			Sherpa.Decode(_recognizer, _stream);
			decoded = true;
		}

		return decoded && ReadText();
	}

	private bool ReadText() {
		byte** result = Sherpa.GetResult(_recognizer, _stream);

		if (result is null) return false;

		Span<char> text = stackalloc char[_text.Length];
		int length = 0;

		foreach (byte letter in MemoryMarshal.CreateReadOnlySpanFromNullTerminated(*result)) {
			if (length == text.Length) break;

			if (letter == ' ' && (length == 0 || text[length - 1] == ' ')) continue;

			if (letter == ' ' || char.IsAsciiLetterOrDigit((char)letter)) text[length++] = char.ToLowerInvariant((char)letter);
		}

		Sherpa.DestroyResult(result);

		if (text[..length].SequenceEqual(Text)) return false;

		text[..length].CopyTo(_text);
		_length = length;
		return true;
	}

	public void Reset() {
		Sherpa.DestroyStream(_stream);
		_stream = Sherpa.CreateStream(_recognizer);
		_length = 0;
	}

	public void Dispose() {
		if (_stream != 0) Sherpa.DestroyStream(_stream);

		if (_recognizer != 0) Sherpa.DestroyRecognizer(_recognizer);

		_stream = 0;
		_recognizer = 0;
	}
}
