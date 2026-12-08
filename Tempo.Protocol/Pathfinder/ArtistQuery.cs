using System.Text;
using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class ArtistQuery
{
	public static async Task<ArtistPage> FetchAsync(PathfinderClient client, string uri, CancellationToken cancellation) {
		string term = JsonSerializer.Serialize(uri, PathfinderJson.Default.String);
		using JsonDocument document = await client.QueryAsync("queryArtistOverview", $"{{\"uri\":{term},\"locale\":\"\",\"preReleaseV2\":false,\"includeMusicVideoPreviews\":false}}", cancellation);

		if (!TryPath(document.RootElement, out JsonElement artist, "data", "artistUnion")) throw new InvalidDataException("Artist not found.");

		string name = TryPath(artist, out JsonElement profileName, "profile", "name") ? profileName.GetString() ?? string.Empty : string.Empty;
		bool verified = TryPath(artist, out JsonElement verifiedValue, "profile", "verified") && verifiedValue.ValueKind == JsonValueKind.True;
		string? biography = TryPath(artist, out JsonElement bio, "profile", "biography", "text") ? bio.GetString() : null;
		long listeners = TryPath(artist, out JsonElement monthly, "stats", "monthlyListeners") && monthly.ValueKind == JsonValueKind.Number ? monthly.GetInt64() : 0;
		long followers = TryPath(artist, out JsonElement follow, "stats", "followers") && follow.ValueKind == JsonValueKind.Number ? follow.GetInt64() : 0;
		string? header = TryPath(artist, out JsonElement headerImage, "headerImage", "data") ? Largest(headerImage) : TryPath(artist, out JsonElement visualHeader, "visuals", "headerImage") ? Largest(visualHeader) : null;
		string? avatar = TryPath(artist, out JsonElement avatarImage, "visuals", "avatarImage") ? Largest(avatarImage) : null;

		List<ArtistTrack> top = [];

		if (TryPath(artist, out JsonElement topItems, "discography", "topTracks", "items")) {
			foreach (JsonElement item in topItems.EnumerateArray()) {
				if (TryPath(item, out JsonElement track, "track") && Track(track) is { } parsed) top.Add(parsed);
			}
		}

		return new ArtistPage(uri, name, verified, listeners, followers, header, avatar, biography, [.. top], Popular(artist), Grouped(artist, "albums"), Grouped(artist, "singles"), Grouped(artist, "compilations"), Artists(artist), Releases(artist, "relatedContent", "appearsOn", "items"), Playlists(artist));
	}

	private static ArtistTrack? Track(JsonElement track) {
		string uri = Text(track, "uri");

		if (uri.Length == 0) return null;

		long milliseconds = TryPath(track, out JsonElement duration, "duration", "totalMilliseconds") ? duration.GetInt64() : 0;
		string? cover = TryPath(track, out JsonElement coverArt, "albumOfTrack", "coverArt") ? Smallest(coverArt) : null;
		string album = TryPath(track, out JsonElement albumName, "albumOfTrack", "name") ? albumName.GetString() ?? string.Empty : string.Empty;
		long plays = track.TryGetProperty("playcount", out JsonElement count) ? count.ValueKind == JsonValueKind.String && long.TryParse(count.GetString(), out long parsed) ? parsed : count.ValueKind == JsonValueKind.Number ? count.GetInt64() : 0 : 0;
		bool explicitContent = TryPath(track, out JsonElement rating, "contentRating", "label") && rating.GetString() == "EXPLICIT";
		(string[] artistUris, string[] artistNames) = ArtistRefs.Read(track);
		Entity entity = new(EntityKind.Track, uri, Text(track, "name"), ArtistNames(track), cover, TimeSpan.FromMilliseconds(milliseconds), album) { ArtistUris = artistUris, ArtistNames = artistNames, AlbumUri = ArtistRefs.AlbumUri(track) };
		return new ArtistTrack(entity, plays, explicitContent);
	}

	private static Entity[] Releases(JsonElement artist, params ReadOnlySpan<string> path) {
		if (!TryPath(artist, out JsonElement items, path)) return [];

		List<Entity> releases = [];

		foreach (JsonElement item in items.EnumerateArray()) {
			JsonElement album = TryPath(item, out JsonElement releaseItems, "releases", "items") && releaseItems.GetArrayLength() > 0 ? releaseItems[0] : item;

			if (Album(album) is { } entity) releases.Add(entity);
		}

		return [.. releases];
	}

	private static Entity[] Popular(JsonElement artist) {
		Entity[] popular = Releases(artist, "discography", "popularReleasesAlbums", "items");

		if (!TryPath(artist, out JsonElement latest, "discography", "latest") || latest.ValueKind != JsonValueKind.Object || Album(latest) is not { } newest) return popular;

		return [newest, .. popular.Where(entity => entity.Uri != newest.Uri)];
	}

	private static Entity[] Grouped(JsonElement artist, string section) => Releases(artist, "discography", section, "items");

	private static Entity? Album(JsonElement album) {
		string uri = Text(album, "uri");

		if (uri.Length == 0) return null;

		string year = TryPath(album, out JsonElement date, "date", "year") && date.ValueKind == JsonValueKind.Number ? date.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
		string type = Text(album, "type") switch {
			"SINGLE" => "Single",
			"EP" => "EP",
			"COMPILATION" => "Compilation",
			"ALBUM" => "Album",
			_ => string.Empty,
		};
		string subtitle = year.Length > 0 && type.Length > 0 ? $"{year} • {type}" : year + type;
		return new Entity(EntityKind.Album, uri, Text(album, "name"), subtitle, TryPath(album, out JsonElement cover, "coverArt") ? Medium(cover) : null, TimeSpan.Zero);
	}

	private static Entity[] Artists(JsonElement artist) {
		if (!TryPath(artist, out JsonElement items, "relatedContent", "relatedArtists", "items")) return [];

		List<Entity> artists = [];

		foreach (JsonElement item in items.EnumerateArray()) {
			string uri = Text(item, "uri");

			if (uri.Length == 0) continue;

			string name = TryPath(item, out JsonElement profileName, "profile", "name") ? profileName.GetString() ?? string.Empty : string.Empty;
			artists.Add(new Entity(EntityKind.Artist, uri, name, "Artist", TryPath(item, out JsonElement avatar, "visuals", "avatarImage") ? Medium(avatar) : null, TimeSpan.Zero));
		}

		return [.. artists];
	}

	private static Entity[] Playlists(JsonElement artist) {
		if (!TryPath(artist, out JsonElement items, "relatedContent", "discoveredOnV2", "items")) return [];

		List<Entity> playlists = [];

		foreach (JsonElement item in items.EnumerateArray()) {
			if (TryPath(item, out JsonElement data, "data") && SearchQuery.Parse(data) is { } entity) playlists.Add(entity);
		}

		return [.. playlists];
	}

	private static string ArtistNames(JsonElement track) {
		if (!TryPath(track, out JsonElement items, "artists", "items")) return string.Empty;

		StringBuilder builder = new();

		foreach (JsonElement artist in items.EnumerateArray()) {
			if (!TryPath(artist, out JsonElement name, "profile", "name")) continue;

			if (builder.Length > 0) builder.Append(", ");

			builder.Append(name.GetString());
		}

		return builder.ToString();
	}

	private static string? Largest(JsonElement image) => Pick(image, static (width, best) => width > best, 0);

	private static string? Medium(JsonElement image) => Pick(image, static (width, best) => width >= 250 && width < best, int.MaxValue);

	private static string? Smallest(JsonElement image) => Pick(image, static (width, best) => width < best, int.MaxValue);

	private static string? Pick(JsonElement image, Func<int, int, bool> better, int start) {
		if (!image.TryGetProperty("sources", out JsonElement sources) || sources.ValueKind != JsonValueKind.Array || sources.GetArrayLength() == 0) return null;

		string? best = null;
		int bestWidth = start;

		foreach (JsonElement source in sources.EnumerateArray()) {
			int width = source.TryGetProperty("width", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 300;

			if (!better(width, bestWidth)) continue;

			bestWidth = width;
			best = Text(source, "url");
		}

		return best ?? Text(sources[0], "url");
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
}
