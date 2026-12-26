using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;
using Tempo.Protocol.Protobuf;

namespace Tempo.Protocol.Content;

public sealed class ContentService : IContent, IDisposable
{
	private const string SpClient = "https://spclient.wg.spotify.com";
	private const string ImageHost = "https://i.scdn.co/image/";
	private const int ImageLarge = 2;

	private static readonly Func<HttpClient, TrackInfo, CancellationToken, Task<Lyrics?>>[] LyricProviders = [LrcLib.GetAsync, LrcLib.SearchAsync, Netease.GetAsync];

	private readonly ISession _session;
	private static readonly TimeSpan LyricTimeout = TimeSpan.FromSeconds(4);

	private readonly HttpClient _http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(10) });
	private readonly ClientToken _clientToken;

	public ContentService(ISession session) {
		_session = session;
		_clientToken = new ClientToken(_http);
	}

	public async Task<TrackInfo> GetTrackAsync(string uri, CancellationToken cancellation) {
		const int TrackV4 = 10;

		ProtoWriter body = new ProtoWriter().Message(2, new ProtoWriter().String(1, uri).Message(2, new ProtoWriter().Varint(1, TrackV4)));
		byte[] response = await SendAsync(HttpMethod.Post, $"{SpClient}/extended-metadata/v0/extended-metadata?market=from_token", body.Written.ToArray(), cancellation);
		return ParseTrack(uri, ExtensionData(response));
	}

	public async Task<ProfilePage> GetProfilePageAsync(string uri, CancellationToken cancellation) {
		string id = uri[(uri.LastIndexOf(':') + 1)..];
		using HttpRequestMessage request = new(HttpMethod.Get, $"{SpClient}/user-profile-view/v3/profile/{Uri.EscapeDataString(id)}?playlist_limit=10&artist_limit=10&episode_limit=10&market=from_token");
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _session.GetAccessTokenAsync(cancellation));
		request.Headers.Add("client-token", await _clientToken.GetAsync(cancellation));
		request.Headers.Accept.ParseAdd("application/json");
		using HttpResponseMessage response = await _http.SendAsync(request, cancellation);
		string text = await response.Content.ReadAsStringAsync(cancellation);

		if (!response.IsSuccessStatusCode || text.Length == 0 || text[0] != '{') {
			Log.Write($"Profile {id}: HTTP {(int)response.StatusCode} {text[..Math.Min(text.Length, 200)]}");
			throw new InvalidDataException("Couldn't load this profile.");
		}

		using JsonDocument document = JsonDocument.Parse(text);
		JsonElement root = document.RootElement;
		Task<Entity[]> following = PeopleAsync(id, "following", cancellation);
		Task<Entity[]> followers = PeopleAsync(id, "followers", cancellation);
		return new ProfilePage(uri, Str(root, "name"), Str(root, "image_url") is { Length: > 0 } image ? ImageUrl(image) : null, Int(root, "followers_count"), Int(root, "following_count"), Int(root, "total_public_playlists_count"), Items(root, "public_playlists", EntityKind.Playlist), Items(root, "recently_played_artists", EntityKind.Artist)) { Following = await following, Followers = await followers };
	}

	private async Task<Entity[]> PeopleAsync(string id, string section, CancellationToken cancellation) {
		try {
			using HttpRequestMessage request = new(HttpMethod.Get, $"{SpClient}/user-profile-view/v3/profile/{Uri.EscapeDataString(id)}/{section}?market=from_token");
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _session.GetAccessTokenAsync(cancellation));
			request.Headers.Add("client-token", await _clientToken.GetAsync(cancellation));
			request.Headers.Accept.ParseAdd("application/json");
			using HttpResponseMessage response = await _http.SendAsync(request, cancellation);
			string text = await response.Content.ReadAsStringAsync(cancellation);

			if (!response.IsSuccessStatusCode || text.Length == 0 || text[0] != '{') {
				Log.Write($"Profile {section}: HTTP {(int)response.StatusCode}");
				return [];
			}

			using JsonDocument document = JsonDocument.Parse(text);

			if (!document.RootElement.TryGetProperty("profiles", out JsonElement profiles) || profiles.ValueKind != JsonValueKind.Array) return [];

			List<Entity> people = [];

			foreach (JsonElement person in profiles.EnumerateArray()) {
				string uri = Str(person, "uri");

				if (uri.Length == 0) continue;

				EntityKind kind = uri.StartsWith("spotify:artist:", StringComparison.Ordinal) ? EntityKind.Artist : EntityKind.Profile;
				people.Add(new Entity(kind, uri, Str(person, "name"), kind == EntityKind.Artist ? "Artist" : "Profile", Str(person, "image_url") is { Length: > 0 } image ? ImageUrl(image) : null, TimeSpan.Zero));
			}

			return [.. people];
		}
		catch (Exception exception) when (exception is HttpRequestException or JsonException) {
			Log.Write($"Profile {section}: {exception.Message}");
			return [];
		}
	}

	private static Entity[] Items(JsonElement root, string property, EntityKind kind) {
		if (!root.TryGetProperty(property, out JsonElement items) || items.ValueKind != JsonValueKind.Array) return [];

		List<Entity> entities = [];

		foreach (JsonElement item in items.EnumerateArray()) {
			string uri = Str(item, "uri");

			if (uri.Length == 0) continue;

			string subtitle = kind == EntityKind.Artist ? "Artist" : Str(item, "owner_name") is { Length: > 0 } owner ? $"By {owner}" : "Playlist";
			entities.Add(new Entity(kind, uri, Str(item, "name"), subtitle, Str(item, "image_url") is { Length: > 0 } image ? ImageUrl(image) : null, TimeSpan.Zero));
		}

		return [.. entities];
	}

	private static string ImageUrl(string image) {
		if (image.StartsWith("spotify:image:", StringComparison.Ordinal)) return ImageHost + image["spotify:image:".Length..];

		if (image.StartsWith("spotify:mosaic:", StringComparison.Ordinal)) return "https://mosaic.scdn.co/640/" + string.Concat(image["spotify:mosaic:".Length..].Split(':'));

		return image;
	}

	private static string Str(JsonElement element, string property) => element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

	private static int Int(JsonElement element, string property) => element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;

	public async Task<Lyrics?> GetLyricsAsync(TrackInfo track, CancellationToken cancellation) {
		foreach (Func<HttpClient, TrackInfo, CancellationToken, Task<Lyrics?>> provider in LyricProviders) {
			using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
			timeout.CancelAfter(LyricTimeout);

			try {
				if (await provider(_http, track, timeout.Token) is { Lines.Length: > 0 } lyrics) return lyrics;
			}
			catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) {
				Log.Write("Lyrics provider timed out");
			}
			catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException && !cancellation.IsCancellationRequested) {
				Log.Write($"Lyrics provider failed: {exception.Message}");
			}
		}

		return null;
	}

	public async Task<string[]> GetAutoplayAsync(string contextUri, string trackUri, CancellationToken cancellation) {
		ProtoWriter body = new ProtoWriter().String(1, contextUri).String(2, trackUri);
		byte[] response = await SendAsync(HttpMethod.Post, $"{SpClient}/context-resolve/v1/autoplay", body.Written.ToArray(), cancellation);
		List<string> uris = [];

		if (response.Length > 0 && response[0] == (byte)'{') {
			using JsonDocument document = JsonDocument.Parse(response);

			if (!document.RootElement.TryGetProperty("pages", out JsonElement pages)) {
				Log.Write($"Autoplay response: {System.Text.Encoding.UTF8.GetString(response.AsSpan(0, Math.Min(response.Length, 400)))}");
				return [];
			}

			foreach (JsonElement page in pages.EnumerateArray()) {
				if (!page.TryGetProperty("tracks", out JsonElement tracks)) continue;

				foreach (JsonElement track in tracks.EnumerateArray()) {
					if (track.TryGetProperty("uri", out JsonElement value) && value.GetString() is { Length: > 0 } uri && uri != trackUri) uris.Add(uri);
				}
			}

			return [.. uris];
		}

		ProtoReader context = new(response);

		while (context.Find(5)) {
			ProtoReader page = context.Message;

			while (page.Find(4)) {
				ProtoReader track = page.Message;

				if (track.Find(1) && track.String is { Length: > 0 } uri && uri != trackUri) uris.Add(uri);
			}
		}

		return [.. uris];
	}

	public Task MovePlaylistAsync(string uri, string targetUri, bool after, CancellationToken cancellation) {
		if (!uri.StartsWith("spotify:playlist:", StringComparison.Ordinal) || !targetUri.StartsWith("spotify:playlist:", StringComparison.Ordinal) || uri == targetUri) throw new ArgumentException("Only playlists can be reordered.");

		return SendRootlistAsync("MOV", json => {
			json.WriteStartObject("mov");
			json.WriteStartArray("items");
			PlaylistItem(json, uri);
			json.WriteEndArray();
			json.WritePropertyName(after ? "addAfterItem" : "addBeforeItem");
			PlaylistItem(json, targetUri);
			json.WriteEndObject();
		}, cancellation);
	}

	public Task ChangeRootlistAsync(string[] playlistUris, bool add, CancellationToken cancellation) {
		if (playlistUris.Length == 0 || !Array.TrueForAll(playlistUris, static uri => uri.StartsWith("spotify:playlist:", StringComparison.Ordinal))) throw new ArgumentException("Only playlists can be added to the rootlist.");

		if (add) {
			string timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);

			return SendRootlistAsync("ADD", json => {
				json.WriteStartObject("add");
				json.WriteBoolean("addFirst", true);
				json.WriteStartArray("items");

				foreach (string uri in playlistUris) {
					json.WriteStartObject();
					json.WriteString("uri", uri);
					json.WriteStartObject("attributes");
					json.WriteString("timestamp", timestamp);
					json.WriteStartArray("formatAttributes");
					json.WriteEndArray();
					json.WriteStartArray("availableSignals");
					json.WriteEndArray();
					json.WriteEndObject();
					json.WriteEndObject();
				}

				json.WriteEndArray();
				json.WriteEndObject();
			}, cancellation);
		}

		return SendRootlistAsync("REM", json => {
			json.WriteStartObject("rem");
			json.WriteBoolean("itemsAsKey", true);
			json.WriteStartArray("items");

			foreach (string uri in playlistUris) {
				json.WriteStartObject();
				json.WriteString("uri", uri);
				json.WriteEndObject();
			}

			json.WriteEndArray();
			json.WriteEndObject();
		}, cancellation);
	}

	public async Task<string?> GetPlaylistAttributeAsync(string playlistUri, string key, CancellationToken cancellation) {
		string id = playlistUri[(playlistUri.LastIndexOf(':') + 1)..];
		using HttpRequestMessage request = new(HttpMethod.Get, $"{SpClient}/playlist/v2/playlist/{Uri.EscapeDataString(id)}?decorate=attributes&from=0&length=0");
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _session.GetAccessTokenAsync(cancellation));
		request.Headers.Add("client-token", await _clientToken.GetAsync(cancellation));
		request.Headers.Accept.ParseAdd("application/json");
		using HttpResponseMessage response = await _http.SendAsync(request, cancellation);
		response.EnsureSuccessStatusCode();
		using JsonDocument document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellation), cancellationToken: cancellation);

		if (!document.RootElement.TryGetProperty("attributes", out JsonElement attributes) || !attributes.TryGetProperty("formatAttributes", out JsonElement format) || format.ValueKind != JsonValueKind.Array) return null;

		foreach (JsonElement attribute in format.EnumerateArray()) {
			if (attribute.TryGetProperty("key", out JsonElement name) && name.ValueEquals(key) && attribute.TryGetProperty("value", out JsonElement value)) return value.GetString();
		}

		return null;
	}

	public async Task<string[]> GetRootlistAsync(CancellationToken cancellation) {
		string user = _session.GetUsername() ?? throw new InvalidOperationException("Not signed in.");
		using HttpRequestMessage request = new(HttpMethod.Get, $"{SpClient}/playlist/v2/user/{Uri.EscapeDataString(user)}/rootlist?decorate=revision,length,attributes,timestamp,owner,capabilities");
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _session.GetAccessTokenAsync(cancellation));
		request.Headers.Add("client-token", await _clientToken.GetAsync(cancellation));
		request.Headers.Accept.ParseAdd("application/json");
		using HttpResponseMessage response = await _http.SendAsync(request, cancellation);
		response.EnsureSuccessStatusCode();
		using JsonDocument document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellation), cancellationToken: cancellation);

		if (!document.RootElement.TryGetProperty("contents", out JsonElement contents) || !contents.TryGetProperty("items", out JsonElement items) || items.ValueKind != JsonValueKind.Array) return [];

		List<string> uris = [];

		foreach (JsonElement item in items.EnumerateArray()) {
			if (item.TryGetProperty("uri", out JsonElement uri) && uri.GetString() is { Length: > 0 } value) uris.Add(value);
		}

		return [.. uris];
	}

	private async Task SendRootlistAsync(string kind, Action<Utf8JsonWriter> op, CancellationToken cancellation) {
		string user = _session.GetUsername() ?? throw new InvalidOperationException("Not signed in.");
		ArrayBufferWriter<byte> buffer = new();

		using (Utf8JsonWriter json = new(buffer)) {
			json.WriteStartObject();
			json.WriteStartArray("deltas");
			json.WriteStartObject();
			json.WriteStartArray("ops");
			json.WriteStartObject();
			json.WriteString("kind", kind);
			op(json);
			json.WriteEndObject();
			json.WriteEndArray();
			json.WriteStartObject("info");
			json.WriteStartObject("source");
			json.WriteString("client", "WEBPLAYER");
			json.WriteEndObject();
			json.WriteEndObject();
			json.WriteEndObject();
			json.WriteEndArray();
			json.WriteBoolean("wantResultingRevisions", false);
			json.WriteBoolean("wantSyncResult", false);
			json.WriteStartArray("nonces");
			json.WriteEndArray();
			json.WriteEndObject();
		}

		using HttpRequestMessage request = new(HttpMethod.Post, $"{SpClient}/playlist/v2/user/{Uri.EscapeDataString(user)}/rootlist/changes");
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _session.GetAccessTokenAsync(cancellation));
		request.Headers.Add("client-token", await _clientToken.GetAsync(cancellation));
		request.Headers.Accept.ParseAdd("application/json");
		request.Content = new ReadOnlyMemoryContent(buffer.WrittenMemory);
		request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
		using HttpResponseMessage response = await _http.SendAsync(request, cancellation);

		if (response.IsSuccessStatusCode) return;

		string text = await response.Content.ReadAsStringAsync(cancellation);
		Log.Write($"Rootlist {kind}: HTTP {(int)response.StatusCode} {text[..Math.Min(text.Length, 200)]}");
		throw new HttpRequestException($"Spotify rejected the library change (HTTP {(int)response.StatusCode}).");
	}

	private const string PlaybackSettings = $"{SpClient}/playback-settings/spotify.playbacksettings.PlaybackSettingsService";
	private const ulong HighestLosslessTier = 6;
	private const int QualitySetting = 1;
	private const int GaplessSetting = 9;
	private const int CrossfadeSetting = 10;
	private const int CrossfadeDurationSetting = 11;

	public async Task<AccountAudio> GetAccountAudioAsync(string deviceId, CancellationToken cancellation) {
		ProtoWriter request = new ProtoWriter()
			.Message(1, new ProtoWriter().Message(1, new ProtoWriter().String(1, deviceId)).Message(2, new ProtoWriter().Varint(1, HighestLosslessTier)))
			.Varint(4, QualitySetting)
			.Varint(4, GaplessSetting)
			.Varint(4, CrossfadeSetting)
			.Varint(4, CrossfadeDurationSetting);

		return ParseAccountAudio(await SendAsync(HttpMethod.Post, $"{PlaybackSettings}/GetSettings", request.Written.ToArray(), cancellation));
	}

	private static AccountAudio ParseAccountAudio(ReadOnlySpan<byte> response) {
		AccountAudio audio = new(null, null, null, null);
		ProtoReader reader = new(response);

		while (reader.Next()) {
			if (reader.Field == 3) audio = ReadSetting(audio, reader.Message);
			else if (reader.Field == 1) {
				ProtoReader device = reader.Message;

				while (device.Find(2)) audio = ReadSetting(audio, device.Message);
			}
		}

		return audio;
	}

	private static AccountAudio ReadSetting(AccountAudio audio, ProtoReader field) {
		int id = 0;
		int value = 0;
		bool saved = false;

		while (field.Next()) {
			switch (field.Field) {
				case 1:
					id = (int)field.Varint;
					break;
				case 2:
					ProtoReader content = field.Message;

					while (content.Next()) {
						if (content.Field is 2 or 3) value = (int)content.Varint;
					}

					break;
				case 3:
					saved = field.Varint != 0;
					break;
			}
		}

		return id switch {
			QualitySetting when saved => audio with { Quality = Math.Clamp(value, 0, AudioSettings.Lossless) },
			GaplessSetting => audio with { Gapless = value != 0 },
			CrossfadeSetting => audio with { Crossfade = value != 0 },
			CrossfadeDurationSetting => audio with { CrossfadeMs = value },
			_ => audio,
		};
	}

	public async Task WriteStreamingQualityAsync(string deviceId, int quality, CancellationToken cancellation) {
		ulong tier = quality == AudioSettings.Lossless ? HighestLosslessTier : (ulong)quality;
		ProtoWriter request = new ProtoWriter()
			.Message(1, new ProtoWriter().String(1, deviceId))
			.Message(2, new ProtoWriter().Varint(1, QualitySetting).Message(2, new ProtoWriter().Varint(3, tier)));

		await SendAsync(HttpMethod.Post, $"{PlaybackSettings}/WriteDeviceValue", request.Written.ToArray(), cancellation);
	}

	public async Task WritePlaybackSettingsAsync(bool gapless, bool crossfade, int crossfadeMs, CancellationToken cancellation) {
		ProtoWriter request = new ProtoWriter()
			.Message(1, new ProtoWriter().Varint(1, GaplessSetting).Message(2, new ProtoWriter().Varint(2, gapless ? 1ul : 0ul)))
			.Message(1, new ProtoWriter().Varint(1, CrossfadeSetting).Message(2, new ProtoWriter().Varint(2, crossfade ? 1ul : 0ul)))
			.Message(1, new ProtoWriter().Varint(1, CrossfadeDurationSetting).Message(2, new ProtoWriter().Varint(3, (ulong)crossfadeMs)));

		await SendAsync(HttpMethod.Post, $"{PlaybackSettings}/WriteUserSettingValue", request.Written.ToArray(), cancellation);
	}

	private static void PlaylistItem(Utf8JsonWriter json, string uri) {
		json.WriteStartObject();
		json.WriteString("uri", uri);
		json.WriteStartObject("attributes");
		json.WriteStartArray("formatAttributes");
		json.WriteEndArray();
		json.WriteStartArray("availableSignals");
		json.WriteEndArray();
		json.WriteEndObject();
		json.WriteEndObject();
	}

	private async Task<byte[]> SendAsync(HttpMethod method, string url, byte[]? protobuf, CancellationToken cancellation) {
		using HttpRequestMessage request = new(method, url);
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _session.GetAccessTokenAsync(cancellation));
		request.Headers.Add("client-token", await _clientToken.GetAsync(cancellation));

		if (protobuf is not null) {
			request.Content = new ByteArrayContent(protobuf);
			request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");
		}

		using HttpResponseMessage response = await _http.SendAsync(request, cancellation);
		response.EnsureSuccessStatusCode();
		return await response.Content.ReadAsByteArrayAsync(cancellation);
	}

	private static byte[] ExtensionData(ReadOnlySpan<byte> response) {
		ProtoReader batch = new(response);

		while (batch.Find(2)) {
			ProtoReader array = batch.Message;

			while (array.Find(3)) {
				ProtoReader data = array.Message;

				while (data.Find(3)) {
					ProtoReader any = data.Message;

					if (any.Find(2)) return any.Bytes.ToArray();
				}
			}
		}

		throw new InvalidDataException("Extended metadata response had no track data.");
	}

	private static TrackInfo ParseTrack(string uri, ReadOnlySpan<byte> payload) {
		ProtoReader reader = new(payload);
		byte[] gid = [];
		string name = string.Empty;
		string album = string.Empty;
		string? cover = null;
		List<string> artists = [];
		List<AudioFile> files = [];
		List<AudioFile> alternativeFiles = [];
		int duration = 0;

		while (reader.Next()) {
			switch (reader.Field) {
				case 1: gid = reader.Bytes.ToArray(); break;
				case 2: name = reader.String; break;
				case 3: ParseAlbum(reader.Message, ref album, ref cover); break;
				case 4: artists.Add(NameOf(reader.Message)); break;
				case 7: duration = (int)((reader.Varint >> 1) ^ (~(reader.Varint & 1) + 1)); break;
				case 12: files.Add(ParseFile(reader.Message)); break;
				case 13: if (alternativeFiles.Count == 0) CollectFiles(reader.Message, alternativeFiles); break;
			}
		}

		if (files.Count == 0) files = alternativeFiles;

		return new TrackInfo(uri, gid, name, album, [.. artists], TimeSpan.FromMilliseconds(duration), cover, [.. files]);
	}

	private static void ParseAlbum(ProtoReader reader, ref string album, ref string? cover) {
		while (reader.Next()) {
			if (reader.Field == 2) album = reader.String;
			else if (reader.Field == 17) cover = ParseImageGroup(reader.Message);
		}
	}

	private static string? ParseImageGroup(ProtoReader reader) {
		string? fallback = null;

		while (reader.Next()) {
			if (reader.Field != 1) continue;

			ProtoReader image = reader.Message;
			byte[]? fileId = null;
			int size = 0;

			while (image.Next()) {
				if (image.Field == 1) fileId = image.Bytes.ToArray();
				else if (image.Field == 2) size = (int)image.Varint;
			}

			if (fileId is null) continue;

			string url = ImageHost + Convert.ToHexStringLower(fileId);

			if (size == ImageLarge) return url;

			fallback ??= url;
		}

		return fallback;
	}

	private static string NameOf(ProtoReader reader) => reader.Find(2) ? reader.String : string.Empty;

	private static AudioFile ParseFile(ProtoReader reader) {
		byte[] fileId = [];
		AudioFormat format = AudioFormat.OggVorbis96;

		while (reader.Next()) {
			if (reader.Field == 1) fileId = reader.Bytes.ToArray();
			else if (reader.Field == 2) format = (AudioFormat)reader.Varint;
		}

		return new AudioFile(fileId, format);
	}

	private static void CollectFiles(ProtoReader reader, List<AudioFile> files) {
		while (reader.Next()) {
			if (reader.Field == 12) files.Add(ParseFile(reader.Message));
		}
	}

	public void Dispose() => _http.Dispose();
}
