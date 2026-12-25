using System.Buffers;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;

namespace Tempo.Protocol.Connect;

public sealed partial class ConnectState
{
	private PlayerQueue _queue = PlayerQueue.Empty;
	private byte[] _previousTracks = "[]"u8.ToArray();
	private Action? _queueChanged;

	public PlayerQueue Queue => _queue;

	public void OnQueueChanged(Action handler) => _queueChanged += handler;

	private void ReadQueue(JsonElement state) {
		List<QueueTrack> tracks = [];

		if (state.TryGetProperty("next_tracks", out JsonElement next) && next.ValueKind == JsonValueKind.Array) {
			foreach (JsonElement track in next.EnumerateArray()) {
				if (track.ValueKind != JsonValueKind.Object || Text(track, "uri") is not { Length: > 0 } uri) continue;

				Dictionary<string, string> metadata = [];

				if (track.TryGetProperty("metadata", out JsonElement values) && values.ValueKind == JsonValueKind.Object) {
					foreach (JsonProperty value in values.EnumerateObject()) {
						if (value.Value.ValueKind == JsonValueKind.String) metadata[value.Name] = value.Value.GetString()!;
					}
				}

				tracks.Add(new QueueTrack(Text(track, "uid"), uri, Text(track, "provider"), metadata));
			}
		}

		_previousTracks = state.TryGetProperty("prev_tracks", out JsonElement previous) && previous.ValueKind == JsonValueKind.Array ? JsonMarshal.GetRawUtf8Value(previous).ToArray() : "[]"u8.ToArray();

		string? description = state.TryGetProperty("context_metadata", out JsonElement context) && context.ValueKind == JsonValueKind.Object && Text(context, "context_description") is { Length: > 0 } text ? text : null;
		string? provider = state.TryGetProperty("track", out JsonElement current) && current.ValueKind == JsonValueKind.Object && Text(current, "provider") is { Length: > 0 } source ? source : null;

		if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty("metadata", out JsonElement playing) && playing.ValueKind == JsonValueKind.Object && (Text(playing, "lexicon_set_type") == "your_dj" || (context.ValueKind == JsonValueKind.Object && Text(context, "lexicon_set_type") == "your_dj"))) description = Station(playing) ?? description;
		_queue = new PlayerQueue(Text(state, "queue_revision"), description, provider, [.. tracks]);
		_queueChanged?.Invoke();
	}

	private static string? Station(JsonElement track) {
		string title = Text(track, "station_title");
		string subtitle = Text(track, "station_subtitle") is { Length: > 0 } text ? text : BasedOn(track);

		if (title.Length == 0) return subtitle.Length > 0 ? subtitle : null;

		return subtitle.Length > 0 ? $"{title} • {subtitle}" : title;
	}

	private static string BasedOn(JsonElement track) {
		string name = Text(track, "source.seed_track_name");
		string artist = Text(track, "source.seed_artist_name");

		if (name.Length == 0) return artist.Length > 0 ? $"Based on {artist}" : string.Empty;

		return artist.Length > 0 ? $"Based on {name} by {artist}" : $"Based on {name}";
	}

	public async Task<bool> SkipToAsync(string deviceName, string uid, string uri, CancellationToken cancellation) {
		try {
			await EnsureRegisteredAsync(cancellation);

			if (!_devices.TryGetValue(deviceName, out string? target)) return false;

			ArrayBufferWriter<byte> buffer = new(512);

			using (Utf8JsonWriter writer = new(buffer)) {
				writer.WriteStartObject();
				writer.WriteStartObject("command");
				writer.WriteString("endpoint", "skip_next");
				writer.WriteStartObject("track");
				writer.WriteString("uri", uri);

				if (uid.Length > 0) writer.WriteString("uid", uid);

				writer.WriteEndObject();
				writer.WriteEndObject();
				writer.WriteEndObject();
			}

			using HttpRequestMessage request = await CreateAsync(HttpMethod.Post, $"{Endpoint}/v1/player/command/from/{_deviceId}/to/{target}", buffer.WrittenSpan.ToArray(), cancellation);
			using HttpResponseMessage response = await _http.SendAsync(request, cancellation);

			if (response.IsSuccessStatusCode) return true;

			Log.Write($"Connect: skip_to {(int)response.StatusCode} {await Snippet(response, cancellation)}");
			return false;
		}
		catch (Exception exception) when (exception is HttpRequestException or WebSocketException or JsonException or OperationCanceledException or InvalidDataException) {
			Log.Write($"Connect: skip_to failed: {exception.Message}");
			return false;
		}
	}

	public async Task<bool> SetQueueAsync(string deviceName, Func<QueueTrack[], QueueTrack[]?> edit, CancellationToken cancellation) {
		try {
			await EnsureRegisteredAsync(cancellation);

			if (!_devices.TryGetValue(deviceName, out string? target)) {
				Log.Write($"Connect: set_queue skipped, {deviceName} not in cluster");
				return false;
			}

			PlayerQueue queue = _queue;

			if (queue.Next.Length == 0 || queue.Revision.Length == 0 || edit(queue.Next) is not { } next) {
				Log.Write($"Connect: set_queue skipped ({queue.Next.Length} tracks, revision {queue.Revision})");
				return false;
			}

			ArrayBufferWriter<byte> buffer = new(16384);

			using (Utf8JsonWriter writer = new(buffer)) {
				writer.WriteStartObject();
				writer.WriteStartObject("command");
				writer.WriteString("endpoint", "set_queue");
				writer.WriteStartArray("next_tracks");

				foreach (QueueTrack track in next) {
					writer.WriteStartObject();
					writer.WriteString("uri", track.Uri);

					if (track.Uid.Length > 0) writer.WriteString("uid", track.Uid);

					writer.WriteString("provider", track.Provider);
					writer.WriteStartObject("metadata");

					foreach ((string key, string value) in track.Metadata) writer.WriteString(key, value);

					writer.WriteEndObject();
					writer.WriteEndObject();
				}

				writer.WriteEndArray();
				writer.WritePropertyName("prev_tracks");
				writer.WriteRawValue(_previousTracks, skipInputValidation: true);
				writer.WriteString("queue_revision", queue.Revision);
				writer.WriteEndObject();
				writer.WriteEndObject();
			}

			using HttpRequestMessage request = await CreateAsync(HttpMethod.Post, $"{Endpoint}/v1/player/command/from/{_deviceId}/to/{target}", buffer.WrittenSpan.ToArray(), cancellation);
			using HttpResponseMessage response = await _http.SendAsync(request, cancellation);

			if (response.IsSuccessStatusCode) return true;

			Log.Write($"Connect: set_queue {(int)response.StatusCode} {await Snippet(response, cancellation)}");
			return false;
		}
		catch (Exception exception) when (exception is HttpRequestException or WebSocketException or JsonException or OperationCanceledException or InvalidDataException) {
			Log.Write($"Connect: set_queue failed: {exception.Message}");
			return false;
		}
	}
}
