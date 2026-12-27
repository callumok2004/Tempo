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
	private const int OpenFrames = 3;
	private const int CloseGap = 600 * Millisecond;
	private const float QuietestSpeech = 0.0015f;
	private const float SpeechOverNoise = 3f;
	private const float FloorFall = 0.2f;
	private const float FloorRise = 0.004f;

	private const int LongestHistory = 600;
	private const int KeptHistory = 400;
	private const float SpottedScore = -1.6f;
	private const int FirstCheck = 80 * Millisecond;
	private const int CheckGap = 200 * Millisecond;
	private const int CheckTime = 250 * Millisecond;
	private const int AsideTime = 3000 * Millisecond;
	private const int NameReach = 16;
	private const int NameDelay = 4;
	private const float FurthestName = 12f;

	private const int ReadGap = 300 * Millisecond;
	private const int SettleGap = 160 * Millisecond;
	private const int NoiseGap = 300 * Millisecond;
	private const int PauseGap = 240 * Millisecond;
	private const int RequestGap = 600 * Millisecond;
	private const int GiveUpGap = 1500 * Millisecond;
	private const int WaitForCommand = 5000 * Millisecond;
	private const int LongestCommand = 10000 * Millisecond;
	private const float FurthestGuess = 12f;

	private readonly float[] _preroll = new float[Preroll];
	private readonly float[] _frames = new float[Conformer.LongestFrames * Filterbank.Bands];
	private readonly Filterbank _bank = new();
	private readonly Spotter _spotter = new();
	private Recognizer? _recognizer;
	private int _prerollAt;
	private int _prerollLength;
	private int _count;

	private float _floor = QuietestSpeech;
	private int _loudFrames;
	private bool _open;
	private bool _spotted;
	private bool _checking;
	private long _clock;
	private long _lastLoud;
	private long _spottedAt;
	private long _checkAt;
	private long _awakeAt;
	private long _readAt;
	private long _spokenAt;

	private int _spottedFrame;
	private int _nameFirst;
	private int _nameLast;
	private VoiceCommand _command;
	private bool _addressed;
	private bool _guessed;

	public bool Awake { get; private set; }

	public bool Listening => _open || Awake;

	public string Heard { get; private set; } = string.Empty;

	public float Level { get; private set; }

	public string? Error { get; private set; }

	private long Quiet => _clock - _lastLoud;

	public void Load() {
		try {
			_recognizer = new Recognizer(Path.Combine(AppContext.BaseDirectory, "Voice"));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			Fail(exception);
		}
	}

	private void Fail(Exception exception) {
		Core.Log.Write($"Voice: {exception.Message}");
		Error = "Voice files are missing";
		Forget();
		changed();
	}

	public void Feed(ReadOnlySpan<float> samples) {
		while (samples.Length > 0 && Error is null) {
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

			if (_loudFrames >= OpenFrames) Open();
		}

		if (Awake) Follow();
		else if (_checking && _clock >= _checkAt) Check();

		if (_open && Quiet >= CloseGap && !_checking) _open = false;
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

	private void Open() {
		if (!Awake) {
			_bank.Reset();
			_spotter.Reset();
			_spotted = false;
			_count = 0;
		}

		_open = true;
		int start = (_prerollAt - _prerollLength + _preroll.Length) % _preroll.Length;
		int first = Math.Min(_prerollLength, _preroll.Length - start);
		Listen(_preroll.AsSpan(start, first));
		Listen(_preroll.AsSpan(0, _prerollLength - first));
		_prerollLength = 0;
	}

	private void Listen(ReadOnlySpan<float> samples) {
		while (samples.Length > 0) {
			ReadOnlySpan<float> part = samples[..Math.Min(samples.Length, _bank.Free)];
			samples = samples[part.Length..];
			_bank.Accept(part);

			while (_count < Conformer.LongestFrames && _bank.Read(_frames.AsSpan(_count * Filterbank.Bands, Filterbank.Bands))) {
				_count++;

				if (!Awake) Spot();
			}
		}
	}

	private void Spot() {
		_spotter.Accept(_frames.AsSpan((_count - 1) * Filterbank.Bands, Filterbank.Bands));
		bool spotted = _spotter.Score > SpottedScore;

		if (spotted && !_spotted && !_checking) {
			_checking = true;
			_spottedAt = _clock;
			_spottedFrame = _count;
			_checkAt = _clock + FirstCheck;
		}

		_spotted = spotted;

		if (_count < LongestHistory) return;

		_frames.AsSpan((_count - KeptHistory) * Filterbank.Bands, KeptHistory * Filterbank.Bands).CopyTo(_frames);
		_spottedFrame -= _count - KeptHistory;
		_count = KeptHistory;
	}

	private void Check() {
		if (!Read()) return;

		bool named = FindName();

		if (named && Understand()) {
			Awake = true;
			_awakeAt = _clock;
			_checking = false;
			changed();
		}
		else if (named ? Quiet < PauseGap && _clock - _spottedAt < AsideTime : _clock - _spottedAt < CheckTime) _checkAt = _clock + CheckGap;
		else {
			_checking = false;
			_recognizer!.Close();
		}
	}

	private bool FindName() {
		if (WakeWord.Find(_recognizer!.Text, out int start, out int end)) {
			(_nameFirst, _nameLast) = (_recognizer.StepOf(start), _recognizer.StepOf(end - 1));
			return true;
		}

		int spotted = _spottedFrame / Conformer.FramesPerResult;
		return !Awake && _recognizer.FindName(Math.Max(0, spotted - NameReach), Math.Min(_recognizer.Steps, spotted + NameDelay), out _nameFirst, out _nameLast) <= FurthestName;
	}

	private bool Read() {
		try {
			_recognizer!.Read(_frames.AsSpan(0, _count * Filterbank.Bands));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException) {
			Fail(exception);
			return false;
		}

		_readAt = _clock;
		return true;
	}

	private void Follow() {
		if (_readAt < _lastLoud + SettleGap && (Quiet >= SettleGap || _clock - _readAt >= ReadGap)) {
			if (!Read()) return;

			FindName();
			Understand();
			changed();
		}

		long quiet = _clock - _awakeAt >= LongestCommand || _count == Conformer.LongestFrames ? GiveUpGap : Math.Max(Quiet, _readAt - _spokenAt - NoiseGap);

		if (_command.Action != VoiceAction.None) {
			if (quiet >= GetGap()) Finish(_command);
		}
		else if (_addressed ? quiet >= GiveUpGap : _clock - _awakeAt >= WaitForCommand) Finish(new VoiceCommand(_addressed ? VoiceAction.None : VoiceAction.Cancel));
	}

	private int GetGap() => _command.Partial && _command.Action != VoiceAction.Resume ? GiveUpGap : _command.Partial || _guessed || _command.Text.Length > 0 ? RequestGap : PauseGap;

	private bool Understand() {
		ReadOnlySpan<char> text = _recognizer!.Text;
		int start = FindWord(text, _nameFirst);
		int end = FindWord(text, _nameLast + 1);
		bool called = WakeWord.IsCall(text[..start]);

		if (text.Length > 0) _spokenAt = _readAt - ((_count - ((_recognizer.StepOf(text.Length - 1) + 1) * Conformer.FramesPerResult)) * Filterbank.Hop);

		_command = CommandParser.Read(text, start, end, out _addressed);
		_guessed = _command.Action == VoiceAction.None && Quiet >= SettleGap && (_addressed ? Guess(_nameLast + 1, _recognizer.Steps) : !called && Guess(0, _nameFirst));
		ReadOnlySpan<char> heard = text[end..].Trim();

		if (heard.IsEmpty && _command.Action != VoiceAction.None) heard = text[..start].Trim();

		if (!heard.SequenceEqual(Heard)) Heard = heard.ToString();

		return called || _command.Action != VoiceAction.None;
	}

	private int FindWord(ReadOnlySpan<char> text, int step) {
		int at = 0;

		while (at < text.Length && _recognizer!.StepOf(at) < step) at = text[at..].IndexOf(' ') is >= 0 and int space ? at + space + 1 : text.Length;

		return at;
	}

	private bool Guess(int first, int last) {
		if (first >= last) return false;

		VoiceCommand guess = CommandParser.Parse(_recognizer!.Match(first, last, out float cost));

		if (cost > FurthestGuess) return false;

		_command = guess;
		return true;
	}

	private void Finish(VoiceCommand result) {
		command(result);
		Forget();
		changed();
	}

	private void Forget() {
		_recognizer?.Close();
		Awake = false;
		_open = false;
		_checking = false;
		_prerollLength = 0;
		_loudFrames = 0;
	}

	public void Dispose() => _recognizer?.Close();
}
