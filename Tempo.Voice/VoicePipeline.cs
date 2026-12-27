using System.Numerics;
using System.Runtime.InteropServices;

using Tempo.Common.Voice;
using Tempo.Voice.Audio;
using Tempo.Voice.Commands;
using Tempo.Voice.Speech;

namespace Tempo.Voice;

internal sealed class VoicePipeline(Action changed, Action<VoiceCommand> command) : IDisposable
{
	private const int Millisecond = AudioCapture.SampleRate / 1000;
	private const int Frame = 20 * Millisecond;
	private const int Preroll = 500 * Millisecond;
	private const int Tail = 800 * Millisecond;
	private const int OpenFrames = 3;
	private const int PauseGap = 350 * Millisecond;
	private const int ForgetGap = 600 * Millisecond;
	private const int RequestGap = 800 * Millisecond;
	private const int GiveUpGap = 1500 * Millisecond;
	private const int StallGap = 800 * Millisecond;
	private const int WaitForCommand = 5000 * Millisecond;
	private const int LongestCommand = 12000 * Millisecond;
	private const int LongestSpeech = 20000 * Millisecond;
	private const int UnloadAfter = 60000 * Millisecond;
	private const int LongestAside = 6;
	private const float QuietestSpeech = 0.0015f;
	private const float SpeechOverNoise = 3f;
	private const float FloorFall = 0.2f;
	private const float FloorRise = 0.004f;

	private static readonly float[] Silence = new float[Tail];

	private readonly float[] _preroll = new float[Preroll];
	private int _prerollAt;
	private int _prerollLength;

	private Recognizer? _recognizer;
	private float _floor = QuietestSpeech;
	private int _loudFrames;
	private bool _open;
	private bool _heardAnything;
	private long _clock;
	private long _lastLoud;
	private long _openedAt;
	private long _awakeAt;
	private long _textAt;

	public bool Awake { get; private set; }

	public string Heard { get; private set; } = string.Empty;

	public float Level { get; private set; }

	public bool Failed { get; private set; }

	public bool Loaded => _recognizer is not null;

	public void Feed(ReadOnlySpan<float> samples) {
		while (samples.Length > 0) {
			ReadOnlySpan<float> frame = samples[..Math.Min(Frame, samples.Length)];
			samples = samples[frame.Length..];
			FeedFrame(frame);
		}
	}

	private void FeedFrame(ReadOnlySpan<float> frame) {
		_clock += frame.Length;
		float level = MathF.Sqrt(Energy(frame) / frame.Length);
		bool loud = level > MathF.Max(QuietestSpeech, _floor * SpeechOverNoise);
		_floor += (level - _floor) * (level < _floor ? FloorFall : FloorRise);
		_loudFrames = loud ? _loudFrames + 1 : 0;
		Level = level;

		if (loud) _lastLoud = _clock;

		if (_open) Listen(frame);
		else {
			Remember(frame);

			if (_loudFrames >= OpenFrames && !Open()) return;
		}

		if (_open && _clock - _lastLoud >= PauseGap) Pause();

		Decide();
	}

	private static float Energy(ReadOnlySpan<float> frame) {
		ReadOnlySpan<Vector<float>> vectors = MemoryMarshal.Cast<float, Vector<float>>(frame);
		Vector<float> sum = Vector<float>.Zero;

		foreach (ref readonly Vector<float> vector in vectors) sum += vector * vector;

		float energy = Vector.Sum(sum);

		foreach (float sample in frame[(vectors.Length * Vector<float>.Count)..]) energy += sample * sample;

		return energy;
	}

	private void Remember(ReadOnlySpan<float> frame) {
		int first = Math.Min(frame.Length, _preroll.Length - _prerollAt);
		frame[..first].CopyTo(_preroll.AsSpan(_prerollAt));
		frame[first..].CopyTo(_preroll);
		_prerollAt = (_prerollAt + frame.Length) % _preroll.Length;
		_prerollLength = Math.Min(_preroll.Length, _prerollLength + frame.Length);
	}

	private bool Open() {
		if (_recognizer is null && (Failed || !Load())) return false;

		_open = true;

		if (!_heardAnything) _openedAt = _clock;

		int start = (_prerollAt - _prerollLength + _preroll.Length) % _preroll.Length;
		int first = Math.Min(_prerollLength, _preroll.Length - start);
		Listen(_preroll.AsSpan(start, first));

		if (first < _prerollLength) Listen(_preroll.AsSpan(0, _prerollLength - first));

		_prerollLength = 0;
		return true;
	}

	private bool Load() {
		try {
			_recognizer = Recognizer.Load();
		}
		catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException) {
			Core.Log.Write($"Voice: {exception.Message}");
		}

		if (_recognizer is not null) return true;

		Failed = true;
		changed();
		return false;
	}

	private void Listen(ReadOnlySpan<float> samples) {
		_heardAnything = true;

		if (_recognizer!.Accept(samples)) Understand();
	}

	private void Pause() {
		_open = false;

		if (_recognizer!.Accept(Silence)) Understand();
	}

	private void Understand() {
		_textAt = _clock;
		ReadOnlySpan<char> text = _recognizer!.Text;

		if (!WakeWord.Find(text, out int start, out int end)) return;

		bool woke = !Awake;

		if (woke && text[..start].Count(' ') > LongestAside && CommandParser.Read(text, start, end, out _).Action == VoiceAction.None) return;

		if (woke) {
			Awake = true;
			_awakeAt = _clock;
		}

		ReadOnlySpan<char> heard = text[end..].Trim();

		if (heard.IsEmpty && CommandParser.Read(text, start, end, out _).Action != VoiceAction.None) heard = text[..start].Trim();

		if (!woke && heard.SequenceEqual(Heard)) return;

		Heard = heard.ToString();
		changed();
	}

	private void Decide() {
		long quiet = _clock - _lastLoud;

		if (!Awake) {
			if (_heardAnything && (!_open && quiet >= ForgetGap || _clock - _openedAt >= LongestSpeech)) Forget();
			else if (_recognizer is not null && !_heardAnything && quiet >= UnloadAfter) Unload();

			return;
		}

		quiet = Math.Max(quiet, _clock - _textAt - StallGap);

		if (_clock - _awakeAt >= LongestCommand) quiet = GiveUpGap;

		if (quiet < PauseGap) return;

		ReadOnlySpan<char> text = _recognizer!.Text;

		if (!WakeWord.Find(text, out int start, out int end)) {
			Finish(new VoiceCommand(VoiceAction.Cancel));
			return;
		}

		VoiceCommand read = CommandParser.Read(text, start, end, out bool addressed);

		if (read.Action == VoiceAction.None) {
			if (addressed ? quiet >= GiveUpGap : _clock - _awakeAt >= WaitForCommand) Finish(new VoiceCommand(addressed ? VoiceAction.None : VoiceAction.Cancel));

			return;
		}

		if (quiet >= (read.Partial ? GiveUpGap : read.Text.Length > 0 ? RequestGap : PauseGap)) Finish(read);
	}

	private void Finish(VoiceCommand result) {
		Awake = false;
		command(result);
		Forget();
		changed();
	}

	private void Forget() {
		_recognizer?.Reset();
		_heardAnything = false;
		_openedAt = _clock;
		_open = false;
	}

	private void Unload() {
		_recognizer?.Dispose();
		_recognizer = null;
	}

	public void Dispose() => Unload();
}
