using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;
using Tempo.Protocol.Content;

namespace Tempo.Protocol.Connect;

public sealed partial class ConnectState : IConnect, IDisposable
{
	private const string Endpoint = "https://spclient.wg.spotify.com/connect-state";
	private const string DealerResolve = "https://apresolve.spotify.com/?type=dealer";
	private const string FallbackDealer = "dealer.spotify.com";

	private readonly ISession _session;
	private readonly HttpClient _http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });
	private readonly ClientToken _clientToken;
	private readonly SemaphoreSlim _gate = new(1, 1);
	private readonly CancellationTokenSource _lifetime = new();
	private readonly string _deviceId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20));

	private ClientWebSocket? _dealer;
	private TaskCompletionSource<string>? _greeting;
	private int _reconnecting;
	private string? _connectionId;
	private string? _sessionId;
	private Dictionary<string, string> _devices = [];

	public ConnectState(ISession session) {
		_session = session;
		_clientToken = new ClientToken(_http);
	}

	private string ObserverId => $"hobs_{_deviceId}";

	public async Task<bool> PlayAsync(string deviceName, string contextUri, string? contextUrl, IReadOnlyList<string> trackUris, string trackUri, string origin, CancellationToken cancellation) {
		try {
			for (int attempt = 0; ; attempt++) {
				await EnsureRegisteredAsync(cancellation);

				if (!_devices.TryGetValue(deviceName, out string? target)) {
					await RegisterAsync(cancellation);

					if (!_devices.TryGetValue(deviceName, out target)) {
						Log.Write($"Connect: {deviceName} not in cluster ({string.Join(", ", _devices.Keys)})");
						return false;
					}
				}

				using HttpRequestMessage request = await CreateAsync(HttpMethod.Post, $"{Endpoint}/v1/player/command/from/{_deviceId}/to/{target}", PlayBody(contextUri, contextUrl, trackUris, trackUri, origin), cancellation);
				using HttpResponseMessage response = await _http.SendAsync(request, cancellation);

				if (response.IsSuccessStatusCode) return true;

				Log.Write($"Connect: play {(int)response.StatusCode} {await Snippet(response, cancellation)}");

				if (response.StatusCode != HttpStatusCode.NotFound) return false;

				_devices = [];

				if (attempt > 0) return false;
			}
		}
		catch (Exception exception) when (exception is HttpRequestException or WebSocketException or JsonException or OperationCanceledException or InvalidDataException) {
			Log.Write($"Connect: play failed: {exception.Message}");
			return false;
		}
	}

	public async Task<bool> ExtendAsync(string deviceName, string contextUri, IReadOnlyList<string> trackUris, CancellationToken cancellation) {
		try {
			await EnsureRegisteredAsync(cancellation);

			if (!_devices.TryGetValue(deviceName, out string? target) || _sessionId is null) {
				Log.Write($"Connect: extend skipped (device {target ?? "missing"}, session {_sessionId ?? "missing"})");
				return false;
			}

			ArrayBufferWriter<byte> buffer = new(4096);

			using (Utf8JsonWriter writer = new(buffer)) {
				writer.WriteStartObject();
				writer.WriteStartObject("command");
				writer.WriteString("endpoint", "update_context");
				writer.WriteStartObject("context");
				writer.WriteString("uri", contextUri);
				WritePages(writer, trackUris);
				writer.WriteEndObject();
				writer.WriteString("session_id", _sessionId);
				writer.WriteEndObject();
				writer.WriteEndObject();
			}

			using HttpRequestMessage request = await CreateAsync(HttpMethod.Post, $"{Endpoint}/v1/player/command/from/{_deviceId}/to/{target}", buffer.WrittenSpan.ToArray(), cancellation);
			using HttpResponseMessage response = await _http.SendAsync(request, cancellation);

			if (response.IsSuccessStatusCode) return true;

			Log.Write($"Connect: extend {(int)response.StatusCode} {await Snippet(response, cancellation)}");
			return false;
		}
		catch (Exception exception) when (exception is HttpRequestException or WebSocketException or JsonException or OperationCanceledException or InvalidDataException) {
			Log.Write($"Connect: extend failed: {exception.Message}");
			return false;
		}
	}

	private static void WritePages(Utf8JsonWriter writer, IReadOnlyList<string> trackUris) {
		writer.WriteStartArray("pages");
		writer.WriteStartObject();
		writer.WriteStartArray("tracks");

		foreach (string uri in trackUris) {
			writer.WriteStartObject();
			writer.WriteString("uri", uri);
			writer.WriteEndObject();
		}

		writer.WriteEndArray();
		writer.WriteEndObject();
		writer.WriteEndArray();
	}

	private static byte[] PlayBody(string contextUri, string? contextUrl, IReadOnlyList<string> trackUris, string trackUri, string origin) {
		ArrayBufferWriter<byte> buffer = new(4096);

		using (Utf8JsonWriter writer = new(buffer)) {
			writer.WriteStartObject();
			writer.WriteStartObject("command");
			writer.WriteString("endpoint", "play");
			writer.WriteStartObject("context");
			writer.WriteString("uri", contextUri);
			if (trackUris.Count == 0) writer.WriteString("url", contextUrl ?? $"context://{contextUri}");
			else WritePages(writer, trackUris);

			writer.WriteEndObject();
			writer.WriteStartObject("play_origin");
			writer.WriteString("feature_identifier", origin);
			writer.WriteString("referrer_identifier", origin);
			writer.WriteEndObject();
			writer.WriteStartObject("options");

			if (trackUri.Length > 0) {
				writer.WriteStartObject("skip_to");
				writer.WriteString("track_uri", trackUri);
				writer.WriteEndObject();
			}

			writer.WriteEndObject();
			writer.WriteEndObject();
			writer.WriteEndObject();
		}

		return buffer.WrittenSpan.ToArray();
	}

	private async Task EnsureRegisteredAsync(CancellationToken cancellation) {
		if (_dealer is { State: WebSocketState.Open } && _devices.Count > 0) return;

		await _gate.WaitAsync(cancellation);

		try {
			if (_dealer is not { State: WebSocketState.Open }) await ConnectDealerAsync(cancellation);
			else if (_devices.Count > 0) return;

			await RegisterAsync(cancellation);
		}
		finally {
			_gate.Release();
		}
	}

	private async Task ConnectDealerAsync(CancellationToken cancellation) {
		ClientWebSocket? previous = _dealer;
		_dealer = null;
		_connectionId = null;
		previous?.Dispose();

		string token = await _session.GetAccessTokenAsync(cancellation);
		TaskCompletionSource<string> greeting = new(TaskCreationOptions.RunContinuationsAsynchronously);
		ClientWebSocket socket = new();
		socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
		socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(20);

		try {
			await socket.ConnectAsync(new Uri($"wss://{await ResolveDealerAsync(cancellation)}/?access_token={token}"), cancellation);
			_greeting = greeting;
			_ = Task.Run(() => ReceiveAsync(socket));
			_connectionId = await greeting.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellation);
			_dealer = socket;
		}
		catch (Exception exception) {
			socket.Dispose();

			if (exception is TimeoutException) throw new InvalidDataException("Dealer sent no connection id.");

			throw;
		}

		_ = Task.Run(() => PingAsync(socket));
	}

	public void Attach() {
		if (_dealer is not { State: WebSocketState.Open }) _ = ReconnectAsync();
	}

	private async Task ReconnectAsync() {
		if (Interlocked.Exchange(ref _reconnecting, 1) == 1) return;

		try {
			for (int retry = 0; ; retry++) {
				try {
					await EnsureRegisteredAsync(_lifetime.Token);
					return;
				}
				catch (Exception exception) when (exception is HttpRequestException or WebSocketException or JsonException or InvalidDataException or OperationCanceledException && !_lifetime.IsCancellationRequested) {
					if (retry == 0) Log.Write($"Connect: dealer connection failed: {exception.Message}; retrying");
				}

				await Task.Delay(TimeSpan.FromSeconds(Math.Min(60, 1 << Math.Min(retry, 6))), _lifetime.Token);
			}
		}
		catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException) {
		}
		finally {
			Volatile.Write(ref _reconnecting, 0);
		}
	}

	private async Task<string> ResolveDealerAsync(CancellationToken cancellation) {
		try {
			using JsonDocument document = JsonDocument.Parse(await _http.GetStringAsync(DealerResolve, cancellation));

			foreach (JsonElement dealer in document.RootElement.GetProperty("dealer").EnumerateArray()) {
				if (dealer.GetString() is { Length: > 0 } address) return address;
			}
		}
		catch (Exception exception) when (exception is HttpRequestException or JsonException or KeyNotFoundException) {
		}

		return FallbackDealer;
	}

	private async Task ReceiveAsync(ClientWebSocket socket) {
		byte[] chunk = new byte[16384];
		ArrayBufferWriter<byte> message = new(16384);

		try {
			while (socket.State == WebSocketState.Open) {
				ValueWebSocketReceiveResult result = await socket.ReceiveAsync(chunk.AsMemory(), _lifetime.Token);

				if (result.MessageType == WebSocketMessageType.Close) break;

				message.Write(chunk.AsSpan(0, result.Count));

				if (!result.EndOfMessage) continue;

				HandleMessage(message.WrittenSpan);
				message.ResetWrittenCount();
			}
		}
		catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException) {
		}

		if (_lifetime.IsCancellationRequested || !ReferenceEquals(socket, _dealer)) return;

		Log.Write("Connect: dealer dropped; reconnecting");
		socket.Dispose();
		await ReconnectAsync();
	}

	private Action? _libraryChanged;

	public void OnLibraryChanged(Action handler) => _libraryChanged += handler;

	private Action? _playbackSettingsChanged;

	public void OnPlaybackSettingsChanged(Action handler) => _playbackSettingsChanged += handler;

	private void HandleMessage(ReadOnlySpan<byte> data) {
		try {
			Utf8JsonReader reader = new(data);
			using JsonDocument document = JsonDocument.ParseValue(ref reader);
			JsonElement root = document.RootElement;

			if (_connectionId is null && root.TryGetProperty("headers", out JsonElement headers) && headers.TryGetProperty("Spotify-Connection-Id", out JsonElement id) && id.GetString() is { Length: > 0 } connection) _greeting?.TrySetResult(connection);

			if (root.TryGetProperty("payloads", out JsonElement payloads) && payloads.ValueKind == JsonValueKind.Array && payloads.GetArrayLength() > 0 && payloads[0].ValueKind == JsonValueKind.Object && payloads[0].TryGetProperty("cluster", out JsonElement cluster)) ReadCluster(cluster);

			if (!root.TryGetProperty("uri", out JsonElement uri) || uri.GetString() is not { } path) return;

			if (path.Contains("social-connect", StringComparison.Ordinal)) _ = RefreshJamAsync(_lifetime.Token);
			else if (path.StartsWith("hm://playlist/v2/user/", StringComparison.Ordinal) && path.EndsWith("/rootlist", StringComparison.Ordinal)) _libraryChanged?.Invoke();
			else if (path.Contains("playback-settings/user-settings-update", StringComparison.Ordinal) || path.Contains("playback-settings/device-settings-fields-update", StringComparison.Ordinal)) _playbackSettingsChanged?.Invoke();
		}
		catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException) {
			Log.Write($"Connect: bad dealer message: {exception.Message}");
		}
	}

	private async Task PingAsync(ClientWebSocket socket) {
		byte[] ping = "{\"type\":\"ping\"}"u8.ToArray();

		try {
			while (socket.State == WebSocketState.Open) {
				await Task.Delay(TimeSpan.FromSeconds(30), _lifetime.Token);
				await socket.SendAsync(ping, WebSocketMessageType.Text, true, _lifetime.Token);
			}
		}
		catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException) {
		}
	}

	private async Task RegisterAsync(CancellationToken cancellation) {
		byte[] body = "{\"member_type\":\"CONNECT_STATE\",\"device\":{\"device_info\":{\"capabilities\":{\"can_be_player\":false,\"hidden\":true,\"needs_full_player_state\":true}}}}"u8.ToArray();
		using HttpRequestMessage request = await CreateAsync(HttpMethod.Put, $"{Endpoint}/v1/devices/{ObserverId}", body, cancellation);
		request.Headers.Add("X-Spotify-Connection-Id", _connectionId);
		using HttpResponseMessage response = await _http.SendAsync(request, cancellation);
		string text = await response.Content.ReadAsStringAsync(cancellation);

		if (!response.IsSuccessStatusCode) {
			Log.Write($"Connect: register {(int)response.StatusCode} {text[..Math.Min(text.Length, 300)]}");
			return;
		}

		using JsonDocument document = JsonDocument.Parse(text);
		ReadCluster(document.RootElement);
	}

	private void ReadCluster(JsonElement cluster) {
		if (cluster.TryGetProperty("player_state", out JsonElement state) && state.ValueKind == JsonValueKind.Object) {
			if (state.TryGetProperty("session_id", out JsonElement session) && session.GetString() is { Length: > 0 } id) _sessionId = id;

			ReadQueue(state);
		}

		if (!cluster.TryGetProperty("devices", out JsonElement map)) return;

		Dictionary<string, string> devices = [];
		List<ConnectDevice> all = [];
		string active = cluster.TryGetProperty("active_device_id", out JsonElement activeId) ? activeId.GetString() ?? string.Empty : string.Empty;

		foreach (JsonProperty device in map.EnumerateObject()) {
			if (!device.Value.TryGetProperty("name", out JsonElement name) || name.GetString() is not { Length: > 0 } label) continue;

			devices[label] = device.Name;
			bool hidden = device.Value.TryGetProperty("capabilities", out JsonElement capabilities) && capabilities.TryGetProperty("hidden", out JsonElement hide) && hide.ValueKind == JsonValueKind.True;

			if (!hidden) all.Add(new ConnectDevice(device.Name, label, device.Value.TryGetProperty("device_type", out JsonElement type) ? type.GetString() ?? string.Empty : string.Empty, device.Name == active));
		}

		_devices = devices;
		_allDevices = [.. all];
	}

	private ConnectDevice[] _allDevices = [];

	public async Task<ConnectDevice[]> GetDevicesAsync(CancellationToken cancellation) {
		try {
			await EnsureRegisteredAsync(cancellation);
			await RegisterAsync(cancellation);
		}
		catch (Exception exception) when (exception is HttpRequestException or WebSocketException or JsonException or InvalidDataException) {
			Log.Write($"Connect: devices failed: {exception.Message}");
		}

		return _allDevices;
	}

	public async Task<bool> TransferAsync(string deviceId, CancellationToken cancellation) {
		try {
			await EnsureRegisteredAsync(cancellation);
			string from = _allDevices.FirstOrDefault(device => device.Active)?.Id ?? _deviceId;
			byte[] body = "{\"transfer_options\":{\"restore_paused\":\"restore\"}}"u8.ToArray();
			using HttpRequestMessage request = await CreateAsync(HttpMethod.Post, $"{Endpoint}/v1/connect/transfer/from/{from}/to/{deviceId}", body, cancellation);
			using HttpResponseMessage response = await _http.SendAsync(request, cancellation);

			if (response.IsSuccessStatusCode) return true;

			Log.Write($"Connect: transfer {(int)response.StatusCode} {await Snippet(response, cancellation)}");
			return false;
		}
		catch (Exception exception) when (exception is HttpRequestException or WebSocketException or JsonException or OperationCanceledException or InvalidDataException) {
			Log.Write($"Connect: transfer failed: {exception.Message}");
			return false;
		}
	}

	private async Task<HttpRequestMessage> CreateAsync(HttpMethod method, string url, byte[]? body, CancellationToken cancellation) {
		HttpRequestMessage request = new(method, url);
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _session.GetAccessTokenAsync(cancellation));
		request.Headers.Add("client-token", await _clientToken.GetAsync(cancellation));

		if (body is null) return request;

		request.Content = new ByteArrayContent(body);
		request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
		return request;
	}

	private static async Task<string> Snippet(HttpResponseMessage response, CancellationToken cancellation) {
		string text = await response.Content.ReadAsStringAsync(cancellation);
		return text[..Math.Min(text.Length, 300)];
	}

	public void Dispose() {
		_lifetime.Cancel();
		_dealer?.Dispose();
		_http.Dispose();
	}
}
