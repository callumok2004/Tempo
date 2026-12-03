using System.Text;
using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;

namespace Tempo.Protocol.Pathfinder;

public static class CollectionQuery
{
	public static async Task<Collection> FetchAsync(PathfinderClient client, string uri, int offset, int limit, CancellationToken cancellation) {
		string quoted = JsonSerializer.Serialize(uri, PathfinderJson.Default.String);

		if (uri.StartsWith("spotify:album:", StringComparison.Ordinal)) {
			using JsonDocument album = await client.QueryAsync("getAlbum", $"{{\"uri\":{quoted},\"locale\":\"\",\"offset\":{offset},\"limit\":{limit}}}", cancellation);
			return Album(uri, album.RootElement);
		}

		if (uri.StartsWith("spotify:collection", StringComparison.Ordinal) || uri.Contains(":collection", StringComparison.Ordinal)) {
			using JsonDocument liked = await client.QueryAsync("fetchLibraryTracks", $"{{\"offset\":{offset},\"limit\":{limit}}}", cancellation);
			return LikedSongs(uri, liked.RootElement);
		}

		using JsonDocument playlist = await client.QueryAsync("fetchPlaylist", $"{{\"uri\":{quoted},\"offset\":{offset},\"limit\":{limit},\"enableWatchFeedEntrypoint\":false,\"includeEpisodeContentRatingsV2\":false}}", cancellation);
		return Playlist(uri, playlist.RootElement);
	}

	private static Collection Playlist(string uri, JsonElement root) {
		if (!TryPath(root, out JsonElement playlist, "data", "playlistV2")) throw Unexpected("fetchPlaylist", root);

		List<CollectionTrack> tracks = [];
		int total = 0;

		if (playlist.TryGetProperty("content", out JsonElement content)) {
			total = Int(content, "totalCount");

			if (content.TryGetProperty("items", out JsonElement items)) {
				foreach (JsonElement entry in items.EnumerateArray()) {
					if (!TryPath(entry, out JsonElement data, "itemV2", "data")) continue;

					DateTimeOffset? added = TryPath(entry, out JsonElement addedAt, "addedAt", "isoString") && DateTimeOffset.TryParse(addedAt.GetString(), out DateTimeOffset parsed) ? parsed : null;

					if (Track(data, added, tracks.Count + 1) is { } track) tracks.Add(track);
				}
			}
		}

		string owner = TryPath(playlist, out JsonElement ownerName, "ownerV2", "data", "name") ? ownerName.GetString() ?? string.Empty : string.Empty;
		string? image = playlist.TryGetProperty("images", out JsonElement images) && images.TryGetProperty("items", out JsonElement imageItems) && imageItems.GetArrayLength() > 0 ? Largest(imageItems[0]) : null;

		string ownerUri = TryPath(playlist, out JsonElement ownerLink, "ownerV2", "data", "uri") ? ownerLink.GetString() ?? string.Empty : string.Empty;
		return new Collection(uri, LibraryKind.Playlist, Text(playlist, "name"), StripTags(Text(playlist, "description")), owner, image, total, [.. tracks], null) { OwnerUris = [ownerUri], OwnerNames = [owner] };
	}

	private static Collection Album(string uri, JsonElement root) {
		if (!TryPath(root, out JsonElement album, "data", "albumUnion")) throw Unexpected("getAlbum", root);

		List<CollectionTrack> tracks = [];
		string albumName = Text(album, "name");
		string? cover = album.TryGetProperty("coverArt", out JsonElement coverArt) ? Largest(coverArt) : null;
		int total = 0;

		if (album.TryGetProperty("tracksV2", out JsonElement tracksV2)) {
			total = Int(tracksV2, "totalCount");

			if (tracksV2.TryGetProperty("items", out JsonElement items)) {
				foreach (JsonElement entry in items.EnumerateArray()) {
					if (!entry.TryGetProperty("track", out JsonElement data)) continue;

					string trackUri = Text(data, "uri");
					int number = Int(data, "trackNumber");
					TimeSpan duration = TimeSpan.FromMilliseconds(TryPath(data, out JsonElement ms, "duration", "totalMilliseconds") ? ms.GetInt64() : 0);
					bool playable = !TryPath(data, out JsonElement play, "playability", "playable") || play.ValueKind != JsonValueKind.False;

					(string[] artistUris, string[] artistNames) = ArtistRefs.Read(data);
					tracks.Add(new CollectionTrack(trackUri, Text(data, "name"), Artists(data), albumName, uri, cover, duration, null, playable, number > 0 ? number : tracks.Count + 1) { ArtistUris = artistUris, ArtistNames = artistNames });
				}
			}
		}

		string year = TryPath(album, out JsonElement date, "date", "isoString") && DateTimeOffset.TryParse(date.GetString(), out DateTimeOffset released) ? released.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
		LibraryKind kind = LibraryKind.Album;

		(string[] ownerUris, string[] ownerNames) = ArtistRefs.Read(album);
		return new Collection(uri, kind, albumName, Text(album, "type"), Artists(album), cover, total, [.. tracks], year) { OwnerUris = ownerUris, OwnerNames = ownerNames };
	}

	private static Collection LikedSongs(string uri, JsonElement root) {
		if (!TryPath(root, out JsonElement library, "data", "me", "library", "tracks")) throw Unexpected("fetchLibraryTracks", root);

		List<CollectionTrack> tracks = [];

		if (library.TryGetProperty("items", out JsonElement items)) {
			foreach (JsonElement entry in items.EnumerateArray()) {
				if (!TryPath(entry, out JsonElement data, "track", "data")) continue;

				DateTimeOffset? added = TryPath(entry, out JsonElement addedAt, "addedAt", "isoString") && DateTimeOffset.TryParse(addedAt.GetString(), out DateTimeOffset parsed) ? parsed : null;
				string trackUri = TryPath(entry, out JsonElement raw, "track", "_uri") ? raw.GetString() ?? string.Empty : string.Empty;

				if (Track(data, added, tracks.Count + 1, trackUri) is { } track) tracks.Add(track);
			}
		}

		return new Collection(uri, LibraryKind.LikedSongs, "Liked Songs", string.Empty, string.Empty, "https://misc.scdn.co/liked-songs/liked-songs-300.png", Int(library, "totalCount"), [.. tracks], null);
	}

	private static CollectionTrack? Track(JsonElement data, DateTimeOffset? added, int number, string? fallbackUri = null) {
		string uri = data.TryGetProperty("uri", out JsonElement value) ? value.GetString() ?? string.Empty : fallbackUri ?? string.Empty;

		if (uri.Length == 0) return null;

		string album = string.Empty;
		string? albumUri = null;
		string? image = null;

		if (data.TryGetProperty("albumOfTrack", out JsonElement albumOfTrack)) {
			album = Text(albumOfTrack, "name");
			albumUri = Text(albumOfTrack, "uri");
			image = albumOfTrack.TryGetProperty("coverArt", out JsonElement cover) ? Smallest(cover) : null;
		}

		long milliseconds = TryPath(data, out JsonElement duration, "trackDuration", "totalMilliseconds") || TryPath(data, out duration, "duration", "totalMilliseconds") ? duration.GetInt64() : 0;
		bool playable = !TryPath(data, out JsonElement play, "playability", "playable") || play.ValueKind != JsonValueKind.False;

		(string[] artistUris, string[] artistNames) = ArtistRefs.Read(data);
		return new CollectionTrack(uri, Text(data, "name"), Artists(data), album, albumUri, image, TimeSpan.FromMilliseconds(milliseconds), added, playable, number) { ArtistUris = artistUris, ArtistNames = artistNames };
	}

	private static string Artists(JsonElement data) {
		if (!TryPath(data, out JsonElement items, "artists", "items")) return string.Empty;

		StringBuilder builder = new();

		foreach (JsonElement artist in items.EnumerateArray()) {
			if (!TryPath(artist, out JsonElement name, "profile", "name")) continue;

			if (builder.Length > 0) builder.Append(", ");

			builder.Append(name.GetString());
		}

		return builder.ToString();
	}

	private static string? Largest(JsonElement image) => Pick(image, largest: true);

	private static string? Smallest(JsonElement image) => Pick(image, largest: false);

	private static string? Pick(JsonElement image, bool largest) {
		if (!image.TryGetProperty("sources", out JsonElement sources) || sources.GetArrayLength() == 0) return null;

		string? best = null;
		int bestWidth = largest ? -1 : int.MaxValue;

		foreach (JsonElement source in sources.EnumerateArray()) {
			int width = source.TryGetProperty("width", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 300;

			if (!largest && width < 60) continue;

			if (largest ? width <= bestWidth : width >= bestWidth) continue;

			bestWidth = width;
			best = Text(source, "url");
		}

		return best ?? Text(sources[0], "url");
	}

	private static string StripTags(string text) {
		if (!text.Contains('<')) return System.Net.WebUtility.HtmlDecode(text);

		StringBuilder builder = new(text.Length);
		bool inTag = false;

		foreach (char character in text) {
			if (character == '<') inTag = true;
			else if (character == '>') inTag = false;
			else if (!inTag) builder.Append(character);
		}

		return System.Net.WebUtility.HtmlDecode(builder.ToString());
	}

	private static bool TryPath(JsonElement element, out JsonElement result, params ReadOnlySpan<string> path) {
		result = element;

		foreach (string segment in path) {
			if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(segment, out result) || result.ValueKind == JsonValueKind.Null) return false;
		}

		return true;
	}

	private static string Text(JsonElement element, string property) =>
		element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

	private static int Int(JsonElement element, string property) =>
		element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;

	private static InvalidDataException Unexpected(string operation, JsonElement root) {
		string raw = root.GetRawText();
		Log.Write($"Pathfinder {operation} unexpected response: {raw[..Math.Min(raw.Length, 600)]}");
		return new InvalidDataException($"Spotify returned an unexpected {operation} response.");
	}
}
