using System.Runtime.InteropServices;

namespace Tempo.Voice.Speech;

internal static unsafe partial class Sherpa
{
	private const string Library = "sherpa-onnx-c-api";

	[StructLayout(LayoutKind.Sequential)]
	public struct ModelConfig
	{
		public byte* Encoder;
		public byte* Decoder;
		public byte* Joiner;
		public byte* ParaformerEncoder;
		public byte* ParaformerDecoder;
		public byte* ZipformerCtc;
		public byte* Tokens;
		public int Threads;
		public byte* Provider;
		public int Debug;
		public byte* ModelType;
		public byte* ModelingUnit;
		public byte* BpeVocabulary;
		public byte* TokensBuffer;
		public int TokensBufferSize;
		public byte* NemoCtc;
		public byte* ToneCtc;
		public byte* KaldiDirectory;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct RecognizerConfig
	{
		public int SampleRate;
		public int FeatureSize;
		public ModelConfig Model;
		public byte* DecodingMethod;
		public int MaxActivePaths;
		public int EnableEndpoint;
		public float SilenceWithoutText;
		public float SilenceWithText;
		public float LongestUtterance;
		public byte* HotwordsFile;
		public float HotwordsScore;
		public byte* CtcGraph;
		public int CtcMaxActive;
		public byte* RuleFsts;
		public byte* RuleFars;
		public float BlankPenalty;
		public byte* HotwordsBuffer;
		public int HotwordsBufferSize;
		public byte* HomophoneDirectory;
		public byte* HomophoneLexicon;
		public byte* HomophoneRules;
	}

	[LibraryImport(Library, EntryPoint = "SherpaOnnxCreateOnlineRecognizer")]
	public static partial nint CreateRecognizer(RecognizerConfig* config);

	[LibraryImport(Library, EntryPoint = "SherpaOnnxDestroyOnlineRecognizer")]
	public static partial void DestroyRecognizer(nint recognizer);

	[LibraryImport(Library, EntryPoint = "SherpaOnnxCreateOnlineStream")]
	public static partial nint CreateStream(nint recognizer);

	[LibraryImport(Library, EntryPoint = "SherpaOnnxDestroyOnlineStream")]
	public static partial void DestroyStream(nint stream);

	[LibraryImport(Library, EntryPoint = "SherpaOnnxOnlineStreamAcceptWaveform")]
	public static partial void AcceptWaveform(nint stream, int sampleRate, float* samples, int count);

	[LibraryImport(Library, EntryPoint = "SherpaOnnxIsOnlineStreamReady")]
	public static partial int IsReady(nint recognizer, nint stream);

	[LibraryImport(Library, EntryPoint = "SherpaOnnxDecodeOnlineStream")]
	public static partial void Decode(nint recognizer, nint stream);

	[LibraryImport(Library, EntryPoint = "SherpaOnnxGetOnlineStreamResult")]
	public static partial byte** GetResult(nint recognizer, nint stream);

	[LibraryImport(Library, EntryPoint = "SherpaOnnxDestroyOnlineRecognizerResult")]
	public static partial void DestroyResult(byte** result);
}
