using Tempo.Common.Voice;
using Tempo.Core;
using Tempo.Voice.Audio;

namespace Tempo.Voice;

public sealed class VoiceListener : IVoice, IDisposable
{
	private const int IdleIntervalMs = 100;
	private const int ListeningIntervalMs = 33;
	private const int RetryIntervalMs = 3000;
	private const int BufferSize = 4096;

	private const float QuietestDecibels = -58f;
	private const float LoudestDecibels = -18f;

	private readonly Lock _gate = new();
	private Action? _changed;
	private Action<VoiceCommand>? _command;
	private Worker? _worker;

	public void OnChanged(Action handler) => _changed += handler;

	public void OnCommand(Action<VoiceCommand> handler) => _command += handler;

	public VoiceState GetState() => _worker is not { } worker ? VoiceState.Off : worker.Pipeline.Awake ? VoiceState.Listening : VoiceState.Waiting;

	public string? GetError() => _worker?.Error;

	public string GetHeard() => _worker?.Pipeline.Heard ?? string.Empty;

	public float GetLevel() => _worker is { } worker ? Math.Clamp(((20f * MathF.Log10(worker.Pipeline.Level + 1e-7f)) - QuietestDecibels) / (LoudestDecibels - QuietestDecibels), 0f, 1f) : 0f;

	public Microphone[] GetMicrophones() {
		int initialized = CoreAudio.CoInitializeEx(0, 0);
		Microphone[] found = AudioCapture.List();

		if (initialized >= 0) CoreAudio.CoUninitialize();

		return found;
	}

	public void Start(string? microphoneId) {
		lock (_gate) {
			_worker?.Stop();
			_worker = new Worker(microphoneId, () => _changed?.Invoke(), command => _command?.Invoke(command));
		}

		_changed?.Invoke();
	}

	public void Stop() {
		lock (_gate) {
			_worker?.Stop();
			_worker = null;
		}

		_changed?.Invoke();
	}

	public void Dispose() => Stop();

	private sealed class Worker
	{
		private readonly string? _microphoneId;
		private readonly Action _changed;
		private readonly ManualResetEvent _stop = new(false);

		public Worker(string? microphoneId, Action changed, Action<VoiceCommand> command) {
			_microphoneId = microphoneId;
			_changed = changed;
			Pipeline = new VoicePipeline(changed, command);
			new Thread(Run) { IsBackground = true, Name = "Voice", Priority = ThreadPriority.BelowNormal }.Start();
		}

		public VoicePipeline Pipeline { get; }

		public string? Error { get; private set; }

		public void Stop() => _stop.Set();

		private void Run() {
			_ = CoreAudio.CoInitializeEx(0, 0);
			float[] buffer = new float[BufferSize];
			AudioCapture? capture = null;
			int interval = 0;

			while (!_stop.WaitOne(interval)) {
				capture ??= Open();
				int read = -1;

				while (capture is not null && (read = capture.Read(buffer)) > 0) Pipeline.Feed(buffer.AsSpan(0, read));

				if (read < 0) {
					capture?.Dispose();
					capture = null;
					interval = RetryIntervalMs;
				}
				else interval = Pipeline.Awake ? ListeningIntervalMs : IdleIntervalMs;

				if (Pipeline.Failed) {
					SetError("Voice files are missing");
					break;
				}
			}

			capture?.Dispose();
			Pipeline.Dispose();
			CoreAudio.CoUninitialize();
		}

		private AudioCapture? Open() {
			AudioCapture? capture = AudioCapture.Open(_microphoneId, out string? error);
			SetError(error);
			return capture;
		}

		private void SetError(string? error) {
			if (Error == error) return;

			Error = error;

			if (error is not null) Log.Write($"Voice: {error}");

			_changed();
		}
	}
}
