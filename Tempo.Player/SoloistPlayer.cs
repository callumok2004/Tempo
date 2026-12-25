using System.Buffers;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Tempo.Common.Spotify;
using Tempo.Core;
using Tempo.Core.Native;

namespace Tempo.Player;

public sealed class SoloistPlayer : IPlayer, IDisposable
{
	private const string DeviceName = IConnect.LocalDeviceName;
	private const int ExpiredExitCode = 10;

	private static string Executable => Path.Combine(AppContext.BaseDirectory, "Soloist", "soloist.exe");

	private static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tempo", "soloist");

	private static string KeyPath => Path.Combine(UserData.Directory, "soloist.key");

	private readonly List<Action> _handlers = [];
	private readonly Lock _gate = new();
	private readonly SemaphoreSlim _sendLock = new(1, 1);
	private readonly CancellationTokenSource _lifetime = new();
	private readonly IContent _content;
	private readonly IConnect _connect;

	public SoloistPlayer(IContent content, IConnect connect) {
		_content = content;
		_connect = connect;
		_connect.OnQueueChanged(Notify);
	}

	private Process? _process;
	private ClientWebSocket? _socket;
	private Task? _startup;

	private PlaybackState _state;
	private TrackInfo? _track;
	private string? _context;
	private string? _error;
	private string? _setup = "Starting Soloist...";
	private bool _loggedIn;
	private bool _active;
	private bool _shuffle;
	private string? _quality;
	private float _volume = LoadVolume();
	private float _savedVolume = -1f;

	private static string VolumePath => Path.Combine(UserData.Directory, "volume.txt");

	private static float LoadVolume() {
		try {
			if (File.Exists(VolumePath) && float.TryParse(File.ReadAllText(VolumePath), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float volume)) return Math.Clamp(volume, 0f, 1f);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
		}

		return 0.5f;
	}

	private static void SaveVolume(float volume) {
		try {
			File.WriteAllText(VolumePath, volume.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
		}
	}

	private long _anchorPosition;
	private long _anchorTimestamp;
	private double _anchorSpeed;

	public PlaybackState GetState() => _state;

	public TrackInfo? GetTrack() => _track;

	public string? GetContextUri() => _context;

	public float GetVolume() => _volume;

	public string? GetError() => _error;

	public string? GetSetupMessage() => _setup;

	public bool GetShuffle() => _shuffle;

	public string? GetQuality() => _quality;

	public TimeSpan GetPosition() {
		if (_track is null) return TimeSpan.Zero;

		long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		double position = _anchorPosition + ((now - _anchorTimestamp) * _anchorSpeed);
		return TimeSpan.FromMilliseconds(Math.Clamp(position, 0d, _track.Duration.TotalMilliseconds));
	}

	public void OnChanged(Action handler) {
		lock (_gate) _handlers.Add(handler);

		EnsureStarted();
	}

	private int _generation;

	public void Play(string uri) => _ = PlayAsync(uri, Interlocked.Increment(ref _generation));

	private const int RefillThreshold = 10;

	private string? _autoplayContext;
	private List<string> _autoplayTracks = [];
	private int _refilling;

	private void RefillAutoplay() {
		if (_autoplayContext is null || _context != _autoplayContext || _upcoming.Length >= RefillThreshold || _track is null) return;

		if (Interlocked.Exchange(ref _refilling, 1) == 1) return;

		string context = _autoplayContext;
		string seed = _track.Uri;

		_ = Task.Run(async () => {
			try {
				string[] more = await _content.GetAutoplayAsync(context, seed, _lifetime.Token);

				if (_autoplayContext != context || _context != context) return;

				HashSet<string> known = [.. _autoplayTracks];
				List<string> tracks = [.. _autoplayTracks, .. more.Where(known.Add)];

				if (tracks.Count == _autoplayTracks.Count) return;

				if (await _connect.ExtendAsync(DeviceName, context, tracks, _lifetime.Token) && _autoplayContext == context) {
					_autoplayTracks = tracks;
					Log.Write($"Soloist: autoplay extended to {tracks.Count} tracks");
					RequestQueue();
				}
			}
			catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or InvalidDataException or JsonException or InvalidOperationException) {
				Log.Write($"Soloist: autoplay refill failed: {exception.Message}");
			}
			finally {
				Volatile.Write(ref _refilling, 0);
			}
		});
	}

	private async Task PlayAsync(string uri, int generation) {
		_error = null;
		_autoplayContext = null;

		if (uri.StartsWith("spotify:track:", StringComparison.Ordinal)) {
			string[] autoplay = [];

			try {
				autoplay = await _content.GetAutoplayAsync(uri, uri, _lifetime.Token);
				Log.Write($"Soloist: autoplay returned {autoplay.Length} tracks");
			}
			catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or InvalidDataException or JsonException or InvalidOperationException) {
				Log.Write($"Soloist: autoplay failed: {exception.Message}");
			}

			if (generation != _generation) return;

			if (autoplay.Length > 0) {
				_autoplayContext = uri;
				_autoplayTracks = [uri, .. autoplay];
				await PlayContextAsync(uri, uri, _autoplayTracks);
				return;
			}
		}

		if (!_active) await SendAsync("activate", null);

		if (uri == DjUri && await PlayDjAsync()) return;

		await SendAsync("play", writer => writer.WriteString("uri", uri));
	}

	private const string DjUri = "spotify:playlist:37i9dQZF1EYkqdzj48dyYq";

	private async Task<bool> PlayDjAsync() {
		string? url;

		try {
			url = await _content.GetPlaylistAttributeAsync(DjUri, "lexicon_context_url", _lifetime.Token);
		}
		catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException) {
			Log.Write($"Soloist: dj context url failed: {exception.Message}");
			return false;
		}

		if (url is not { Length: > 0 }) {
			Log.Write("Soloist: dj playlist has no lexicon_context_url");
			return false;
		}

		if (!await _connect.PlayAsync(DeviceName, DjUri, url, [], string.Empty, "home", _lifetime.Token)) return false;

		RequestQueue();
		return true;
	}

	public void TogglePause() {
		if (Redirect(_state == PlaybackState.Playing ? "pause" : "resume", null)) return;

		_ = SendAsync(_state == PlaybackState.Playing ? "pause" : "play", null);
	}

	public void Next() {
		if (Redirect("skip_next", null)) return;

		Log.Write($"Soloist: skip_next from {_track?.Uri}");
		_ = SendAsync("skip_next", null);
	}

	public void Previous() {
		if (Redirect("skip_prev", null)) return;

		_ = SendAsync("skip_prev", null);
	}

	private bool Redirect(string endpoint, Action<System.Text.Json.Utf8JsonWriter>? fields) {
		if (_connect.Jam.Session is not { RedirectCommands: true }) return false;

		_ = _connect.SendJamCommandAsync(endpoint, fields, _lifetime.Token);
		return true;
	}

	public void Stop() => _ = SendAsync("pause", null);

	public void Seek(TimeSpan position) {
		long milliseconds = (long)position.TotalMilliseconds;
		_anchorPosition = milliseconds;
		_anchorTimestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		if (Redirect("seek_to", writer => writer.WriteNumber("value", milliseconds))) return;

		_ = SendAsync("seek", writer => writer.WriteNumber("position_ms", milliseconds));
	}

	public void SetShuffle(bool enabled) => _ = SendAsync("set_shuffle", writer => writer.WriteBoolean("enabled", enabled));

	private RepeatMode _repeat;

	public RepeatMode GetRepeat() => _repeat;

	public void SetRepeat(RepeatMode mode) {
		RepeatMode previous = _repeat;
		_repeat = mode;
		Notify();
		_ = ApplyRepeatAsync(previous, mode);
	}

	private async Task ApplyRepeatAsync(RepeatMode previous, RepeatMode mode) {
		if ((previous == RepeatMode.Track) != (mode == RepeatMode.Track)) await SendAsync("set_repeat_track", writer => writer.WriteBoolean("enabled", mode == RepeatMode.Track));

		if ((previous != RepeatMode.Off) != (mode != RepeatMode.Off)) await SendAsync("set_repeat_context", writer => writer.WriteBoolean("enabled", mode != RepeatMode.Off));
	}

	public void SkipTo(string uid, string uri) => _ = SkipToAsync(uid, uri);

	private async Task SkipToAsync(string uid, string uri) {
		if (await _connect.SkipToAsync(DeviceName, uid, uri, _lifetime.Token)) return;

		Play(uri);
	}

	public void SetVolume(float volume) {
		_volume = Math.Clamp(volume, 0f, 1f);
		int percent = (int)MathF.Round(_volume * 100f);
		_ = SendAsync("set_volume", writer => writer.WriteNumber("volume", percent));
		Notify();
	}

	public bool HasKey() => File.Exists(KeyPath);

	public void SetKey(string key) {
		Directory.CreateDirectory(Path.GetDirectoryName(KeyPath)!);
		if (DataProtection.Protect(Encoding.UTF8.GetBytes(key.Trim())) is not { } encrypted) {
			SetSetup("Couldn't encrypt the Soloist key on this PC.");
			return;
		}

		File.WriteAllBytes(KeyPath, encrypted);

		if (_process is { HasExited: false }) Restart();
		else EnsureStarted();
	}

	private void EnsureStarted() {
		lock (_gate) _startup ??= Task.Run(() => RunAsync(_lifetime.Token));
	}

	private async Task RunAsync(CancellationToken cancellation) {
		while (!cancellation.IsCancellationRequested) {
			try {
				string key = LoadKey() ?? throw new SetupException("Playback needs a Soloist key. Add it in Settings.");

				if (!File.Exists(Executable)) throw new SetupException("Soloist is missing from the build output.");

				Directory.CreateDirectory(Path.Combine(DataDirectory, "data"));
				File.Delete(Path.Combine(DataDirectory, "data", "ws.port"));

				ApplyQualityPrefs();
				SetSetup("Starting Soloist...");
				_process = Launch(key);

				int port = await WaitForPortAsync(_process, cancellation);
				ClientWebSocket socket = new();
				await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), cancellation);
				Interlocked.Exchange(ref _queueRequests, 0);
				_socket = socket;

				await ReceiveLoopAsync(socket, cancellation);
			}
			catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
				return;
			}
			catch (SetupException exception) {
				SetSetup(exception.Message);
				lock (_gate) _startup = null;
				return;
			}
			catch (Exception exception) {
				if (!_restarting) {
					Log.Write($"Soloist: {exception}");
					_error = exception.Message;
					Notify();
				}
			}

			_socket?.Dispose();
			_socket = null;

			if (_process is { HasExited: true, ExitCode: ExpiredExitCode }) {
				SetSetup("This Soloist build has expired. Rebuild Tempo to fetch a new one.");
				return;
			}

			Process? finished = _process;
			_process = null;

			try {
				finished?.Kill();
			}
			catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) {
			}

			finished?.Dispose();

			if (_restarting) _restarting = false;
			else await Task.Delay(TimeSpan.FromSeconds(3), cancellation);
		}
	}

	private string? _codec;

	private void Output(string? line) {
		if (line is not { Length: > 0 }) return;

		Observe(line);

		if (!line.Contains("] ", StringComparison.Ordinal) || line.Contains(" W [", StringComparison.Ordinal) || line.Contains(" E [", StringComparison.Ordinal) || line.Contains("Transition", StringComparison.Ordinal) || line.Contains("reason_end", StringComparison.Ordinal) || line.Contains("next_transition", StringComparison.Ordinal) || line.Contains("unplayable", StringComparison.Ordinal) || line.Contains("AdvanceStuck", StringComparison.Ordinal) || line.Contains("play, context uri", StringComparison.Ordinal)) Log.Write($"soloist: {line}");
	}

	private const int LosslessThreshold = 400_000;

	private static string SettingsPath => Path.Combine(UserData.Directory, "audio.json");

	private AudioSettings? _audio;
	private bool _restarting;
	private bool _resume;
	private long _resumeAt;
	private string? _resumeUri;
	private Timer? _restartTimer;

	public AudioSettings GetAudioSettings() => _audio ??= AccountSettings(LoadAudioSettings());

	private const int GaplessField = 9;
	private const int CrossfadeField = 10;
	private const int CrossfadeDurationField = 11;

	private static AudioSettings AccountSettings(AudioSettings local) {
		byte[] data;

		try {
			data = File.ReadAllBytes(Path.Combine(DataDirectory, "data", "cache", "user_settings"));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			return local;
		}

		ReadOnlySpan<byte> span = data;
		AudioSettings result = local;

		while (Field(ref span, out int number, out ReadOnlySpan<byte> entry)) {
			if (number != 1) continue;

			int id = -1;
			long value = -1;

			while (Field(ref entry, out int inner, out ReadOnlySpan<byte> payload)) {
				if (inner == 2) id = (int)Varint(ref payload);
				else if (inner == 3) {
					while (Field(ref payload, out int kind, out ReadOnlySpan<byte> raw))
						if (kind is 2 or 3) value = Varint(ref raw);
				}
			}

			if (value < 0) continue;

			result = id switch {
				GaplessField => result with { Gapless = value != 0 },
				CrossfadeField => result with { Crossfade = value != 0 },
				CrossfadeDurationField => result with { CrossfadeSeconds = (int)Math.Round(value / 1000.0) },
				_ => result,
			};
		}

		return result;
	}

	private static bool Field(ref ReadOnlySpan<byte> span, out int number, out ReadOnlySpan<byte> payload) {
		payload = default;
		number = 0;

		if (span.IsEmpty) return false;

		long tag = Varint(ref span);
		number = (int)(tag >> 3);

		switch (tag & 7) {
			case 0:
				int start = span.Length;
				ReadOnlySpan<byte> copy = span;
				Varint(ref span);
				payload = copy[..(start - span.Length)];
				return true;
			case 2:
				int length = (int)Varint(ref span);

				if (length < 0 || length > span.Length) return false;

				payload = span[..length];
				span = span[length..];
				return true;
			case 5:
				if (span.Length < 4) return false;

				span = span[4..];
				return true;
			case 1:
				if (span.Length < 8) return false;

				span = span[8..];
				return true;
			default:
				return false;
		}
	}

	private static long Varint(ref ReadOnlySpan<byte> span) {
		long value = 0;
		int shift = 0;

		while (!span.IsEmpty && shift < 64) {
			byte current = span[0];
			span = span[1..];
			value |= (long)(current & 0x7F) << shift;

			if ((current & 0x80) == 0) break;

			shift += 7;
		}

		return value;
	}

	public void SetAudioSettings(AudioSettings settings) {
		_audio = settings;

		try {
			File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, PlayerJson.Default.AudioSettings));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			Log.Write($"Soloist: could not save audio settings: {exception.Message}");
		}

		Notify();
		_restartTimer ??= new Timer(_ => _ = ApplyAsync());
		_restartTimer.Change(700, Timeout.Infinite);
	}

	private async Task ApplyAsync() {
		if (_audio is { } audio) {
			try {
				await _content.WritePlaybackSettingsAsync(audio.Gapless, audio.Crossfade, audio.CrossfadeSeconds * 1000, _lifetime.Token);
			}
			catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException) {
				Log.Write($"Soloist: account playback settings not saved: {exception.Message}");
			}
		}

		Restart();
	}

	private void Restart() {
		if (_process is not { HasExited: false } process) return;

		_resume = _state is PlaybackState.Playing or PlaybackState.Loading;
		_resumeAt = (long)GetPosition().TotalMilliseconds;
		_resumeUri = _track?.Uri;
		_quality = null;
		_codec = null;
		_restarting = true;
		Log.Write("Soloist: restarting to apply audio settings");

		try {
			process.Kill();
		}
		catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) {
		}
	}

	private static AudioSettings LoadAudioSettings() {
		try {
			if (File.Exists(SettingsPath) && JsonSerializer.Deserialize(File.ReadAllText(SettingsPath), PlayerJson.Default.AudioSettings) is { } loaded) return loaded;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) {
		}

		return AudioSettings.Default;
	}

	private string[] Prefs() {
		AudioSettings audio = GetAudioSettings();

		return [
			$"audio.play_bitrate_enumeration={audio.Quality}",
			$"audio.play_bitrate_non_metered_enumeration={audio.Quality}",
			$"audio.crossfade_v2={Flag(audio.Crossfade)}",
			$"audio.crossfade.time_v2={audio.CrossfadeSeconds * 1000}",
			$"audio.gapless_v2={Flag(audio.Gapless)}",
			$"audio.normalize_v2={Flag(audio.Normalize)}",
		];
	}

	private static string Flag(bool value) => value ? "true" : "false";

	private void ApplyQualityPrefs() {
		string users = Path.Combine(DataDirectory, "data", "settings", "Users");

		if (!Directory.Exists(users)) return;

		string[] prefs = Prefs();

		foreach (string directory in Directory.EnumerateDirectories(users)) {
			string path = Path.Combine(directory, "prefs");

			try {
				List<string> lines = File.Exists(path) ? [.. File.ReadAllLines(path)] : [];
				bool changed = lines.RemoveAll(static line => line.StartsWith("audio.play_bitrate_non_metered_migrated=", StringComparison.Ordinal)) > 0;

				foreach (string pref in prefs) {
					string name = pref[..(pref.IndexOf('=') + 1)];
					int index = lines.FindIndex(line => line.StartsWith(name, StringComparison.Ordinal));

					if (index >= 0 && lines[index] == pref) continue;

					if (index >= 0) lines[index] = pref;
					else lines.Add(pref);

					changed = true;
				}

				if (changed) File.WriteAllLines(path, lines);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
				Log.Write($"Soloist: could not set quality prefs: {exception.Message}");
			}
		}
	}

	private void Observe(string line) {
		int average = line.IndexOf("FileStreamer file average bitrate: ", StringComparison.Ordinal);

		if (average >= 0) {
			if (int.TryParse(line.AsSpan(average + 35).Trim(), out int averageBits) && averageBits > 0) SetQuality(averageBits >= LosslessThreshold ? "Lossless" : $"{RoundBitrate(averageBits)} kbps");

			return;
		}

		int codec = line.IndexOf("] codec: ", StringComparison.Ordinal);

		if (codec >= 0) {
			_codec = line[(codec + 9)..].Trim();
			return;
		}

		int bitrate = line.IndexOf("] bitrate: ", StringComparison.Ordinal);

		if (bitrate < 0 || _codec is null) return;

		ReadOnlySpan<char> value = line.AsSpan(bitrate + 11);
		int end = value.IndexOf(' ');

		if (!int.TryParse(end > 0 ? value[..end] : value, out int bits) || bits <= 0) return;

		SetQuality(_codec.Equals("flac", StringComparison.OrdinalIgnoreCase) ? "Lossless" : $"{bits / 1000} kbps {Capitalise(_codec)}");
	}

	private static int RoundBitrate(int bits) {
		int kbps = bits / 1000;

		foreach (int tier in (ReadOnlySpan<int>)[96, 160, 320]) {
			if (Math.Abs(kbps - tier) <= tier / 5) return tier;
		}

		return kbps;
	}

	private void SetQuality(string quality) {
		if (quality == _quality) return;

		_quality = quality;
		Notify();
	}

	private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

	private Process Launch(string key) {
		ProcessStartInfo start = new(Executable) {
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			WorkingDirectory = DataDirectory,
		};

		foreach (string argument in (ReadOnlySpan<string>)["-n", DeviceName, "-k", key, "-D", Path.Combine(DataDirectory, "data"), "-C", Path.Combine(DataDirectory, "cache"), "-w", "127.0.0.1:0", "-v", "-i", ((int)MathF.Round(_volume * 100f)).ToString(System.Globalization.CultureInfo.InvariantCulture)]) start.ArgumentList.Add(argument);

		Process process = ProcessGroup.Start(start) ?? throw new InvalidOperationException("Could not start Soloist.");
		process.OutputDataReceived += (_, line) => Output(line.Data);
		process.ErrorDataReceived += (_, line) => Output(line.Data);
		process.BeginOutputReadLine();
		process.BeginErrorReadLine();
		return process;
	}

	private static async Task<int> WaitForPortAsync(Process process, CancellationToken cancellation) {
		string portFile = Path.Combine(DataDirectory, "data", "ws.port");

		for (int attempt = 0; attempt < 200; attempt++) {
			if (process.HasExited) throw new InvalidOperationException($"Soloist exited during startup (code {process.ExitCode}).");

			if (File.Exists(portFile) && int.TryParse(await File.ReadAllTextAsync(portFile, cancellation), out int port)) return port;

			await Task.Delay(100, cancellation);
		}

		throw new TimeoutException("Soloist did not open its control port.");
	}

	private async Task ReceiveLoopAsync(ClientWebSocket socket, CancellationToken cancellation) {
		ArrayBufferWriter<byte> message = new(16 * 1024);

		while (socket.State == WebSocketState.Open) {
			message.Clear();
			ValueWebSocketReceiveResult result;

			do {
				Memory<byte> chunk = message.GetMemory(8 * 1024);
				result = await socket.ReceiveAsync(chunk, cancellation);
				message.Advance(result.Count);
			}
			while (!result.EndOfMessage);

			if (result.MessageType == WebSocketMessageType.Close) return;

			try {
				using JsonDocument document = JsonDocument.Parse(message.WrittenMemory);
				Handle(document.RootElement);
			}
			catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) {
				Log.Write($"Soloist: bad message {exception.Message}");
			}
		}
	}

	private void Handle(JsonElement root) {
		switch (root.GetProperty("type").GetString()) {
			case "auth_state":
				_loggedIn = root.GetProperty("logged_in").GetBoolean();
				_active = root.GetProperty("is_active").GetBoolean();
				SetSetup(_loggedIn ? null : $"Open Spotify on any device and choose \"{DeviceName}\" in the device list to finish setup.");

				if (_loggedIn) _connect.Attach();

				if (_loggedIn && _resume) {
					_resume = false;
					_ = ResumeAsync();
				}

				break;
			case "playback_state":
				ApplyStatus(root.GetProperty("status").GetString());
				ApplyItem(root.TryGetProperty("item", out JsonElement item) ? item : default);
				ApplyContext(root);
				ApplyPosition(root.GetProperty("position"));
				ApplyVolume(root);
				ApplyOptions(root);

				if (root.TryGetProperty("is_active", out JsonElement active)) _active = active.GetBoolean();

				break;
			case "track_changed":
				ApplyItem(root.TryGetProperty("item", out JsonElement changed) ? changed : default);
				break;
			case "playback_changed":
				ApplyStatus(root.GetProperty("status").GetString());
				break;
			case "position_sync":
				ApplyPosition(root.GetProperty("position"));
				break;
			case "volume_changed":
				ApplyVolume(root);
				break;
			case "device_changed":
				_active = root.GetProperty("is_active").GetBoolean();
				break;
			case "queue_changed":
				if (Interlocked.Decrement(ref _queueRequests) < 0) {
					Interlocked.Exchange(ref _queueRequests, 0);
					RequestQueue();
					return;
				}

				_previous = [.. Entries(root, "previous").Select(static item => item.Track)];
				_queue = Entries(root, "upcoming");

				if (_track is { } playing) _queue = Array.FindAll(_queue, item => item.Source == QueueSource.Queue || item.Track.Uri != playing.Uri);

				_upcoming = [.. _queue.Select(static item => item.Track)];
				RefillAutoplay();
				break;
			case "context_changed":
				ApplyContext(root);
				break;
			case "options_changed":
				ApplyOptions(root);
				break;
			case "error":
				_error = root.TryGetProperty("message", out JsonElement error) ? error.GetString() : "Soloist reported an error.";
				Log.Write($"Soloist error: {_error}");
				break;
			default:
				return;
		}

		Notify();
	}

	private async Task ResumeAsync() {
		long position = _resumeAt;
		string? uri = _resumeUri;

		await SendAsync("activate", null);
		await SendAsync("play", null);

		for (int attempt = 0; attempt < 40 && _state != PlaybackState.Playing; attempt++) await Task.Delay(50);

		if (uri is not null && _track?.Uri != uri) {
			await SendAsync("play", writer => writer.WriteString("uri", uri));

			for (int attempt = 0; attempt < 40 && _track?.Uri != uri; attempt++) await Task.Delay(50);
		}

		if (position > 0) Seek(TimeSpan.FromMilliseconds(position));
	}

	private void ApplyStatus(string? status) {
		_state = Status(status);

		if (_state == PlaybackState.Playing) _error = null;
	}

	private static PlaybackState Status(string? status) => status switch {
		"playing" => PlaybackState.Playing,
		"paused" => PlaybackState.Paused,
		"buffering" => PlaybackState.Loading,
		_ => PlaybackState.Stopped,
	};

	private void ApplyPosition(JsonElement position) {
		_anchorPosition = position.GetProperty("position_ms").GetInt64();
		_anchorTimestamp = position.GetProperty("timestamp_ms").GetInt64();
		_anchorSpeed = position.GetProperty("speed").GetDouble();
	}

	private void ApplyVolume(JsonElement root) {
		if (!root.TryGetProperty("volume", out JsonElement volume) || volume.ValueKind != JsonValueKind.Number) return;

		float value = volume.GetSingle() / 100f;

		if (value == _volume && value == _savedVolume) return;

		_volume = value;
		_savedVolume = value;
		SaveVolume(value);
	}

	private void ApplyOptions(JsonElement root) {
		if (!root.TryGetProperty("options", out JsonElement options) || options.ValueKind != JsonValueKind.Object) return;

		if (options.TryGetProperty("shuffle", out JsonElement shuffle)) _shuffle = shuffle.GetBoolean();

		if (options.TryGetProperty("repeat", out JsonElement repeat) && repeat.ValueKind == JsonValueKind.String) _repeat = repeat.GetString() switch { "track" => RepeatMode.Track, "context" => RepeatMode.Context, _ => RepeatMode.Off };
	}

	private TrackInfo[] _previous = [];
	private TrackInfo[] _upcoming = [];

	public TrackInfo[] GetPreviousTracks() => _previous;

	public TrackInfo[] GetUpcomingTracks() => _upcoming;

	private QueueItem[] _queue = [];
	private int _queueRequests;

	private void RequestQueue() => _ = RequestQueueAsync();

	private async Task RequestQueueAsync() {
		Interlocked.Increment(ref _queueRequests);

		if (!await SendAsync("get_queue", static writer => writer.WriteNumber("limit", 0))) Interlocked.Decrement(ref _queueRequests);
	}

	private sealed record MergedQueue(PlayerQueue Cluster, QueueItem[] Source, QueueItem[] Items);

	private MergedQueue? _merged;

	public QueueItem[] GetQueue() {
		PlayerQueue cluster = _connect.Queue;
		QueueItem[] source = _queue;

		if (cluster.Next.Length == 0) return source;

		if (_merged is { } merged && ReferenceEquals(merged.Cluster, cluster) && ReferenceEquals(merged.Source, source)) return merged.Items;

		QueueItem[] items = Merge(cluster, source);
		_merged = new MergedQueue(cluster, source, items);
		return items;
	}

	private static QueueItem[] Merge(PlayerQueue cluster, QueueItem[] source) {
		Dictionary<string, string> queuedBy = [];
		HashSet<string> narration = [];

		foreach (QueueTrack track in cluster.Next) {
			if (track.Uid.Length == 0) continue;

			if (track.QueuedBy is { } user) queuedBy[track.Uid] = user;

			if (track.Metadata.TryGetValue("is_narration", out string? flag) && flag == "true") narration.Add(track.Uid);
		}

		QueueItem[] queue = narration.Count == 0 ? source : Array.FindAll(source, item => !narration.Contains(item.Uid));
		return queuedBy.Count == 0 ? queue : [.. queue.Select(item => queuedBy.TryGetValue(item.Uid, out string? user) ? item with { QueuedBy = user } : item)];
	}

	public string? GetContextDescription() {
		if (_connect.Queue.ContextDescription is { } description) return description;

		return _context is { } context && (context.EndsWith(":collection", StringComparison.Ordinal) || context.EndsWith(":collection:tracks", StringComparison.Ordinal) || context == "spotify:collection") ? "Liked Songs" : null;
	}

	public bool IsAutoplaying() => _connect.Queue.CurrentProvider == "autoplay";

	public bool IsDj() => _context == DjUri;

	public bool CanJump() => JumpTarget() is not null;

	public void Jump() {
		if (JumpTarget() is { } target) SkipTo(target.Uid, target.Uri);
	}

	private QueueTrack? JumpTarget() {
		QueueTrack[] next = _connect.Queue.Next;
		return Array.Find(next, static track => track.Metadata.ContainsKey("jump_track")) ?? Array.Find(next, static track => track.Metadata.ContainsKey("narration.intro.ssml") || track.Metadata.ContainsKey("narration.jump.ssml"));
	}

	public void RemoveFromQueue(string uid) => EditQueue(tracks => Array.FindIndex(tracks, track => track.Uid == uid) < 0 ? null : Array.FindAll(tracks, track => track.Uid != uid));

	public void ClearQueue() => EditQueue(static tracks => Array.FindAll(tracks, static track => !track.IsQueued));

	public void MoveInQueue(string uid, string targetUid, bool after) => EditQueue(tracks => Move(tracks, uid, targetUid, after));

	private static QueueTrack[]? Move(QueueTrack[] tracks, string uid, string targetUid, bool after) {
		QueueTrack? moved = Array.Find(tracks, track => track.Uid == uid);
		QueueTrack? target = Array.Find(tracks, track => track.Uid == targetUid);

		if (moved is null || target is null || ReferenceEquals(moved, target)) return null;

		List<QueueTrack> list = [.. tracks];
		list.Remove(moved);
		list.Insert(list.IndexOf(target) + (after ? 1 : 0), target.IsQueued ? moved.AsQueued() : moved);
		return [.. list];
	}

	private void EditQueue(Func<QueueTrack[], QueueTrack[]?> edit) => _ = EditQueueAsync(edit);

	private async Task EditQueueAsync(Func<QueueTrack[], QueueTrack[]?> edit) {
		if (!await _connect.SetQueueAsync(IConnect.LocalDeviceName, edit, _lifetime.Token)) return;

		RequestQueue();
	}

	public void AddToQueue(string uri) {
		if (Redirect("add_to_queue", writer => {
			writer.WriteStartObject("track");
			writer.WriteString("uri", uri);
			writer.WriteEndObject();
		})) return;

		_ = SendAsync("add_to_queue", writer => writer.WriteString("uri", uri));
	}

	private static QueueItem[] Entries(JsonElement root, string property) {
		if (!root.TryGetProperty(property, out JsonElement list) || list.ValueKind != JsonValueKind.Array) return [];

		List<QueueItem> items = [];

		foreach (JsonElement entry in list.EnumerateArray()) {
			if (!entry.TryGetProperty("item", out JsonElement item) || ParseItem(item) is not { } track) continue;

			string uid = entry.TryGetProperty("uid", out JsonElement id) ? id.GetString() ?? string.Empty : string.Empty;
			QueueSource source = entry.TryGetProperty("source", out JsonElement kind) ? kind.GetString() switch {
				"queue" => QueueSource.Queue,
				"autoplay" => QueueSource.Autoplay,
				_ => QueueSource.Context,
			} : QueueSource.Context;
			items.Add(new QueueItem(track, uid, source, null));
		}

		return [.. items];
	}

	private void ApplyContext(JsonElement root) {
		_context = root.TryGetProperty("context", out JsonElement context) && context.ValueKind == JsonValueKind.Object && context.TryGetProperty("uri", out JsonElement uri) ? uri.GetString() : null;
	}

	private void ApplyItem(JsonElement item) {
		_track = ParseItem(item);

		if (_track is not null) RequestQueue();
	}

	private static TrackInfo? ParseItem(JsonElement item) {
		if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("uri", out JsonElement uriElement) || uriElement.GetString() is not { Length: > 0 } uri) return null;

		JsonElement decorations = item.TryGetProperty("decorations", out JsonElement value) ? value : default;

		string name = Text(decorations, "identity", "name");
		string album = decorations.ValueKind == JsonValueKind.Object && decorations.TryGetProperty("parent", out JsonElement parent) && parent.TryGetProperty("entity", out JsonElement parentEntity) && parentEntity.TryGetProperty("decorations", out JsonElement parentDecorations) ? Text(parentDecorations, "identity", "name") : string.Empty;

		List<string> artists = [];
		List<string> artistUris = [];

		if (decorations.ValueKind == JsonValueKind.Object && decorations.TryGetProperty("creators", out JsonElement creators)) {
			foreach (JsonElement creator in creators.EnumerateArray()) {
				JsonElement entity = creator.TryGetProperty("entity", out JsonElement inner) ? inner : creator;

				if (!entity.TryGetProperty("decorations", out JsonElement creatorDecorations) || Text(creatorDecorations, "identity", "name") is not { Length: > 0 } artist) continue;

				artists.Add(artist);
				artistUris.Add(entity.TryGetProperty("uri", out JsonElement artistUri) ? artistUri.GetString() ?? string.Empty : string.Empty);
			}
		}

		long duration = decorations.ValueKind == JsonValueKind.Object && decorations.TryGetProperty("playback", out JsonElement playback) && playback.TryGetProperty("duration_ms", out JsonElement durationElement) ? durationElement.GetInt64() : 0;

		string? albumUri = decorations.ValueKind == JsonValueKind.Object && decorations.TryGetProperty("parent", out JsonElement albumParent) && albumParent.TryGetProperty("entity", out JsonElement albumEntity) && albumEntity.TryGetProperty("uri", out JsonElement albumUriElement) ? albumUriElement.GetString() : null;
		return new TrackInfo(uri, [], name, album, [.. artists], TimeSpan.FromMilliseconds(duration), Cover(decorations), []) { ArtistUris = [.. artistUris], AlbumUri = albumUri };
	}

	private static string Text(JsonElement element, string first, string second) =>
		element.ValueKind == JsonValueKind.Object && element.TryGetProperty(first, out JsonElement outer) && outer.TryGetProperty(second, out JsonElement inner) ? inner.GetString() ?? string.Empty : string.Empty;

	private static string? Cover(JsonElement decorations) {
		if (decorations.ValueKind != JsonValueKind.Object || !decorations.TryGetProperty("visual_identity", out JsonElement visual) || !visual.TryGetProperty("cover", out JsonElement covers)) return null;

		string? fallback = null;

		foreach (JsonElement cover in covers.EnumerateArray()) {
			string? url = cover.TryGetProperty("url", out JsonElement value) ? value.GetString() : null;

			if (cover.TryGetProperty("size", out JsonElement size) && size.GetString() == "large") return url;

			fallback ??= url;
		}

		return fallback;
	}

	public void PlayContext(string contextUri, string trackUri, IReadOnlyList<string> trackUris) {
		Interlocked.Increment(ref _generation);
		_ = PlayContextAsync(contextUri, trackUri, trackUris);
	}

	private async Task PlayContextAsync(string contextUri, string trackUri, IReadOnlyList<string> trackUris) {
		_error = null;

		if (!_active) await SendAsync("activate", null);

		if (contextUri == DjUri && await PlayDjAsync()) return;

		bool single = contextUri.StartsWith("spotify:track:", StringComparison.Ordinal);
		IReadOnlyList<string> pages = single || contextUri.Contains(":collection", StringComparison.Ordinal) ? trackUris : [];

		if (await _connect.PlayAsync(DeviceName, contextUri, null, pages, trackUri, single ? "search" : "your_library", _lifetime.Token)) {
			RequestQueue();
			return;
		}

		await SendAsync("play", writer => writer.WriteString("uri", trackUri));
	}

	private async Task<bool> SendAsync(string command, Action<Utf8JsonWriter>? fields) {
		if (_socket is not { State: WebSocketState.Open } socket) {
			_error = _setup ?? "Soloist is not running.";
			Notify();
			return false;
		}

		ArrayBufferWriter<byte> buffer = new(256);

		using (Utf8JsonWriter writer = new(buffer)) {
			writer.WriteStartObject();
			writer.WriteString("type", "command");
			writer.WriteString("command", command);
			fields?.Invoke(writer);
			writer.WriteEndObject();
		}

		await _sendLock.WaitAsync();

		try {
			await socket.SendAsync(buffer.WrittenMemory, WebSocketMessageType.Text, true, _lifetime.Token);
			return true;
		}
		catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) {
			Log.Write($"Soloist: send {command} failed: {exception.Message}");
			return false;
		}
		finally {
			_sendLock.Release();
		}
	}

	private static string? LoadKey() {
		try {
			return File.Exists(KeyPath) && DataProtection.Unprotect(File.ReadAllBytes(KeyPath)) is { } plain ? Encoding.UTF8.GetString(plain) : null;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			return null;
		}
	}

	private void SetSetup(string? message) {
		_setup = message;
		Notify();
	}

	private void Notify() {
		Action[] handlers;

		lock (_gate) handlers = [.. _handlers];

		foreach (Action handler in handlers) handler();
	}

	public void Dispose() {
		_lifetime.Cancel();
		_socket?.Dispose();

		try {
			_process?.Kill();
		}
		catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception) {
		}

		_process?.Dispose();
	}

	private sealed class SetupException(string message) : Exception(message);
}

[JsonSerializable(typeof(AudioSettings))]
public sealed partial class PlayerJson : JsonSerializerContext;
