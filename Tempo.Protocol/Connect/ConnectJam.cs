using System.Buffers;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;

namespace Tempo.Protocol.Connect;

public sealed partial class ConnectState
{
	private const string SocialConnect = "https://spclient.wg.spotify.com/social-connect";

	private static readonly SearchValues<char> TokenChars = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

	private readonly List<Action> _jamHandlers = [];
	private readonly Lock _jamGate = new();
	private string? _jamAttemptId;

	public JamStatus Jam { get; private set; } = new(null, []);

	public void OnJamChanged(Action handler) {
		lock (_jamGate) _jamHandlers.Add(handler);
	}

	private void SetJam(JamStatus status) {
		Jam = status;

		Action[] handlers;

		lock (_jamGate) handlers = [.. _jamHandlers];

		foreach (Action handler in handlers) handler();
	}

	private async Task<string?> LocalDeviceAsync(CancellationToken cancellation) {
		try {
			await EnsureRegisteredAsync(cancellation);

			if (_devices.TryGetValue(IConnect.LocalDeviceName, out string? id)) return id;

			await RegisterAsync(cancellation);
			return _devices.GetValueOrDefault(IConnect.LocalDeviceName);
		}
		catch (Exception exception) when (exception is HttpRequestException or WebSocketException or JsonException or InvalidDataException) {
			Log.Write($"Jam: local device lookup failed: {exception.Message}");
			return null;
		}
	}

	public async Task<JamStatus> RefreshJamAsync(CancellationToken cancellation) {
		try {
			if (await LocalDeviceAsync(cancellation) is not { } device) return Jam;

			(HttpStatusCode status, string text) = await SocialAsync(HttpMethod.Get, $"v2/devices/{device}/jam_status", null, cancellation);

			if (status is HttpStatusCode.NotFound or HttpStatusCode.Gone) {
				SetJam(new JamStatus(null, []));
				return Jam;
			}

			if (status != HttpStatusCode.OK || text.Length == 0) return Jam;

			using JsonDocument document = JsonDocument.Parse(text);
			JsonElement root = document.RootElement;
			JamSession? session = root.TryGetProperty("session", out JsonElement value) && value.ValueKind == JsonValueKind.Object && Flag(value, "active") ? ParseSession(value) : null;
			SetJam(new JamStatus(session, ParseRequests(root)));
		}
		catch (Exception exception) when (exception is HttpRequestException or WebSocketException or JsonException or InvalidDataException or KeyNotFoundException) {
			Log.Write($"Jam: refresh failed: {exception.Message}");
		}
		catch (OperationCanceledException) {
		}

		return Jam;
	}

	public async Task<bool> StartJamAsync(CancellationToken cancellation) {
		if (await LocalDeviceAsync(cancellation) is not { } device) return false;

		return await MutateAsync(HttpMethod.Get, $"v2/sessions/current_or_new?activate=true&local_device_id={device}", null, cancellation);
	}

	public async Task<bool> JoinJamAsync(string link, CancellationToken cancellation) {
		try {
			if (await ResolveJoinTokenAsync(link.Trim(), cancellation) is not { } token) {
				Log.Write($"Jam: no join token in {link}");
				return false;
			}

			if (await LocalDeviceAsync(cancellation) is not { } device) return false;

			_jamAttemptId = Guid.NewGuid().ToString();

			byte[] body = Json(writer => {
				writer.WriteString("join_token", token);
				writer.WriteString("join_type", "deeplinking");
				writer.WriteString("playback_control", "LISTEN_AND_CONTROL");
				writer.WriteString("local_device_id", device);
				writer.WriteString("join_attempt_id", _jamAttemptId);
				writer.WriteString("permission_mode", "FULL");
			});

			return await MutateAsync(HttpMethod.Post, "v3/sessions/join", body, cancellation);
		}
		catch (Exception exception) when (exception is HttpRequestException or WebSocketException or InvalidDataException or UriFormatException) {
			Log.Write($"Jam: join failed: {exception.Message}");
			return false;
		}
	}

	private async Task<string?> ResolveJoinTokenAsync(string link, CancellationToken cancellation) {
		if (TokenFrom(link) is { } direct) return direct;

		if (!Uri.TryCreate(link, UriKind.Absolute, out Uri? uri)) return null;

		using HttpResponseMessage response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellation);

		if (response.RequestMessage?.RequestUri is { } final && TokenFrom(final.ToString()) is { } resolved) return resolved;

		string text = await response.Content.ReadAsStringAsync(cancellation);
		int index = text.IndexOf("socialsession/", StringComparison.Ordinal);
		return index < 0 ? null : TokenFrom(text[index..Math.Min(text.Length, index + 200)]);
	}

	private static string? TokenFrom(string text) {
		foreach (string marker in (ReadOnlySpan<string>)["socialsession/", "socialsession:"]) {
			int index = text.IndexOf(marker, StringComparison.Ordinal);

			if (index < 0) continue;

			ReadOnlySpan<char> rest = text.AsSpan(index + marker.Length);
			int end = rest.IndexOfAnyExcept(TokenChars);
			ReadOnlySpan<char> token = end < 0 ? rest : rest[..end];
			return token.IsEmpty ? null : token.ToString();
		}

		return null;
	}

	public Task<bool> LeaveJamAsync(CancellationToken cancellation) => Jam.Session is { } session ? MutateAsync(HttpMethod.Post, $"v3/sessions/{session.Id}/leave", null, cancellation) : Task.FromResult(false);

	public Task<bool> EndJamAsync(CancellationToken cancellation) => Jam.Session is { } session ? MutateAsync(HttpMethod.Delete, $"v3/sessions/{session.Id}", null, cancellation) : Task.FromResult(false);

	public Task<bool> KickJamMemberAsync(string memberId, CancellationToken cancellation) => Jam.Session is { } session ? MutateAsync(HttpMethod.Post, $"v3/sessions/{session.Id}/member/{memberId}/kick", null, cancellation) : Task.FromResult(false);

	public Task<bool> KickAllJamMembersAsync(CancellationToken cancellation) => Jam.Session is { } session ? MutateAsync(HttpMethod.Post, $"v3/sessions/{session.Id}/participant/all/kick", null, cancellation) : Task.FromResult(false);

	public Task<bool> SetJamQueueOnlyAsync(bool enabled, CancellationToken cancellation) => MutateAsync(HttpMethod.Put, $"v2/sessions/current/queue_only_mode/{(enabled ? "enabled" : "disabled")}", null, cancellation);

	public Task<bool> SetJamVolumeControlAsync(bool enabled, CancellationToken cancellation) => MutateAsync(HttpMethod.Put, $"v2/sessions/current/volume_control/{(enabled ? "ENABLED" : "DISABLED")}", null, cancellation);

	public async Task<bool> AcceptJamRequestAsync(string username, CancellationToken cancellation) {
		string? device = await LocalDeviceAsync(cancellation);

		byte[] body = Json(writer => {
			writer.WriteString("username", username);

			if (device is not null) writer.WriteString("local_device_id", device);
		});

		return await MutateAsync(HttpMethod.Post, "v2/sessions/approval_request/accept", body, cancellation);
	}

	public Task<bool> RejectJamRequestAsync(string username, CancellationToken cancellation) => MutateAsync(HttpMethod.Post, "v2/sessions/approval_request/reject", Json(writer => writer.WriteString("username", username)), cancellation);

	public Task<bool> RejectAllJamRequestsAsync(CancellationToken cancellation) => MutateAsync(HttpMethod.Post, "v2/sessions/approval_request/reject_all", Json(_ => { }), cancellation);

	public Task<bool> RequestJamUpgradeAsync(CancellationToken cancellation) {
		if (Jam.Session is not { } session) return Task.FromResult(false);

		_jamAttemptId ??= Guid.NewGuid().ToString();

		byte[] body = Json(writer => {
			writer.WriteString("session_id", session.Id);
			writer.WriteString("attempt_id", _jamAttemptId);
		});

		return MutateAsync(HttpMethod.Post, "v2/sessions/approval_request/upgrade", body, cancellation);
	}

	public async Task<bool> SendJamCommandAsync(string endpoint, Action<Utf8JsonWriter>? fields, CancellationToken cancellation) {
		if (Jam.Session is not { } session || await LocalDeviceAsync(cancellation) is not { } device) return false;

		byte[] body = Json(writer => {
			writer.WriteStartObject("command");
			writer.WriteString("endpoint", endpoint);
			fields?.Invoke(writer);
			writer.WriteEndObject();
		});

		try {
			(HttpStatusCode status, string text) = await SocialAsync(HttpMethod.Post, $"v2/sessions/{Uri.EscapeDataString(session.Id)}/commands/from/{Uri.EscapeDataString(device)}", body, cancellation);

			if (status is HttpStatusCode.NotFound or HttpStatusCode.Gone) await RefreshJamAsync(cancellation);

			if ((int)status is >= 200 and < 300) return true;

			Log.Write($"Jam: command {endpoint} {(int)status} {text[..Math.Min(text.Length, 300)]}");
			return false;
		}
		catch (Exception exception) when (exception is HttpRequestException or WebSocketException or InvalidDataException) {
			Log.Write($"Jam: command {endpoint} failed: {exception.Message}");
			return false;
		}
	}

	private async Task<bool> MutateAsync(HttpMethod method, string path, byte[]? body, CancellationToken cancellation) {
		try {
			(HttpStatusCode status, string text) = await SocialAsync(method, path, body, cancellation);
			bool ok = (int)status is >= 200 and < 300 || (method == HttpMethod.Delete && status == HttpStatusCode.NotFound);

			if (!ok) Log.Write($"Jam: {method} {path} {(int)status} {text[..Math.Min(text.Length, 300)]}");

			await RefreshJamAsync(cancellation);
			return ok;
		}
		catch (Exception exception) when (exception is HttpRequestException or WebSocketException or InvalidDataException) {
			Log.Write($"Jam: {method} {path} failed: {exception.Message}");
			return false;
		}
		catch (OperationCanceledException) {
			return false;
		}
	}

	private async Task<(HttpStatusCode Status, string Text)> SocialAsync(HttpMethod method, string path, byte[]? body, CancellationToken cancellation) {
		using HttpRequestMessage request = await CreateAsync(method, $"{SocialConnect}/{path}", body, cancellation);
		using HttpResponseMessage response = await _http.SendAsync(request, cancellation);
		return (response.StatusCode, await response.Content.ReadAsStringAsync(cancellation));
	}

	private static byte[] Json(Action<Utf8JsonWriter> write) {
		ArrayBufferWriter<byte> buffer = new(256);

		using (Utf8JsonWriter writer = new(buffer)) {
			writer.WriteStartObject();
			write(writer);
			writer.WriteEndObject();
		}

		return buffer.WrittenSpan.ToArray();
	}

	private static string Text(JsonElement element, string name) => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

	private static bool Flag(JsonElement element, string name) => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

	private static JamSession ParseSession(JsonElement session) {
		List<JamMember> members = [];

		if (session.TryGetProperty("session_members", out JsonElement list) && list.ValueKind == JsonValueKind.Array) {
			foreach (JsonElement member in list.EnumerateArray()) {
				string image = Text(member, "image_url");
				members.Add(new JamMember(Text(member, "id"), Text(member, "username"), Text(member, "display_name"), image.Length > 0 ? image : null, Flag(member, "is_current_user"), Flag(member, "listen_mode"), Flag(member, "is_anonymous")));
			}
		}

		JsonElement capabilities = session.TryGetProperty("user_capabilities", out JsonElement caps) && caps.ValueKind == JsonValueKind.Object ? caps : default;
		bool Capability(string name) => capabilities.ValueKind == JsonValueKind.Object && Flag(capabilities, name);
		string volume = Text(session, "participantVolumeControl");
		string host = session.TryGetProperty("host_device_info", out JsonElement info) && info.ValueKind == JsonValueKind.Object ? Text(info, "device_name") : string.Empty;

		return new JamSession(Text(session, "session_id"), Text(session, "join_session_token"), Text(session, "session_owner_id"), Flag(session, "is_session_owner"), [.. members], Flag(session, "queue_only_mode"), volume.Length > 0 ? volume : "UNAVAILABLE", Flag(session, "redirect_commands"), Capability("invite"), Capability("remove_participants"), Capability("manage_participant_settings"), Capability("ask_to_upgrade"), host);
	}

	private static JamRequest[] ParseRequests(JsonElement root) {
		if (!root.TryGetProperty("request_queue", out JsonElement queue) || queue.ValueKind != JsonValueKind.Object || !queue.TryGetProperty("pending_requests", out JsonElement pending) || pending.ValueKind != JsonValueKind.Array) return [];

		List<JamRequest> requests = [];

		foreach (JsonElement request in pending.EnumerateArray()) requests.Add(new JamRequest(Text(request, "requester_username"), Text(request, "request_type"), Text(request, "playback_control")));

		return [.. requests];
	}
}
