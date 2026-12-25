using System.Text;
using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class SearchQuery
{
	public static async Task<Entity[]> SuggestAsync(PathfinderClient client, string query, CancellationToken cancellation) {
		string term = JsonSerializer.Serialize(query, PathfinderJson.Default.String);
		using JsonDocument document = await client.QueryAsync("searchSuggestions", $"{{\"query\":{term},\"limit\":30,\"numberOfTopResults\":30,\"offset\":0,\"includeAuthors\":false,\"includeAudiobooks\":false,\"includePreReleases\":false}}", cancellation);

		List<Entity> entities = [];

		if (!TryPath(document.RootElement, out JsonElement items, "data", "searchV2", "topResultsV2", "itemsV2")) return [];

		foreach (JsonElement hit in items.EnumerateArray()) {
			if (!TryPath(hit, out JsonElement wrapper, "item")) continue;

			if (Text(wrapper, "__typename") == "SearchAutoCompleteEntity" && TryPath(wrapper, out JsonElement auto, "data")) {
				string text = Text(auto, "text");

				if (text.Length > 0) entities.Add(new Entity(EntityKind.Query, Text(auto, "uri"), text, string.Empty, null, TimeSpan.Zero));

				continue;
			}

			if (TryPath(wrapper, out JsonElement data, "data") && Parse(data) is { } entity) entities.Add(entity);
		}

		return [.. entities];
	}

	public static async Task<SearchResults> SearchAsync(PathfinderClient client, string query, CancellationToken cancellation) {
		string term = JsonSerializer.Serialize(query, PathfinderJson.Default.String);
		using JsonDocument document = await client.QueryAsync("searchDesktop", $"{{\"searchTerm\":{term},\"offset\":0,\"limit\":10,\"numberOfTopResults\":5,\"includeAudiobooks\":false,\"includeArtistHasConcertsField\":false,\"includePreReleases\":false,\"includeLocalConcertsField\":false,\"includeAuthors\":false}}", cancellation);

		if (!TryPath(document.RootElement, out JsonElement search, "data", "searchV2")) return new SearchResults(query, null, [], [], [], [], [], [], [], []);

		Entity? top = null;

		if (TryPath(search, out JsonElement topItems, "topResultsV2", "itemsV2")) {
			foreach (JsonElement hit in topItems.EnumerateArray()) {
				if (TryPath(hit, out JsonElement data, "item", "data") && Parse(data) is { } entity) {
					top = entity;
					break;
				}
			}
		}

		Entity[] tracks = Collect(search, "tracksV2", nested: true);

		return new SearchResults(query, top ?? (tracks.Length > 0 ? tracks[0] : null), tracks, Collect(search, "artists"), Collect(search, "albumsV2"), Collect(search, "playlists"), Collect(search, "podcasts"), Collect(search, "episodes"), Collect(search, "users"), Collect(search, "genres"));
	}

	private static Entity[] Collect(JsonElement search, string section, bool nested = false) {
		if (!TryPath(search, out JsonElement items, section, "items")) return [];

		List<Entity> entities = [];

		foreach (JsonElement wrapper in items.EnumerateArray()) {
			JsonElement data;

			if (nested ? TryPath(wrapper, out data, "item", "data") : TryPath(wrapper, out data, "data")) {
				if (Parse(data) is { } entity) entities.Add(entity);
			}
		}

		return [.. entities];
	}

	public static Entity? Parse(JsonElement data) {
		string uri = Text(data, "uri");

		switch (Text(data, "__typename")) {
			case "Track":
				string album = TryPath(data, out JsonElement albumName, "albumOfTrack", "name") ? albumName.GetString() ?? string.Empty : string.Empty;
				string? cover = TryPath(data, out JsonElement coverArt, "albumOfTrack", "coverArt") ? Image(coverArt) : null;
				long milliseconds = TryPath(data, out JsonElement duration, "duration", "totalMilliseconds") ? duration.GetInt64() : 0;
				(string[] trackArtistUris, string[] trackArtistNames) = ArtistRefs.Read(data);
				return new Entity(EntityKind.Track, uri, Text(data, "name"), Artists(data), cover, TimeSpan.FromMilliseconds(milliseconds), album) { ArtistUris = trackArtistUris, ArtistNames = trackArtistNames, AlbumUri = ArtistRefs.AlbumUri(data) };
			case "Artist":
				string? avatar = TryPath(data, out JsonElement visuals, "visuals", "avatarImage") ? Image(visuals) : null;
				return new Entity(EntityKind.Artist, uri, TryPath(data, out JsonElement name, "profile", "name") ? name.GetString() ?? string.Empty : string.Empty, "Artist", avatar, TimeSpan.Zero);
			case "Album":
				string year = TryPath(data, out JsonElement date, "date", "year") && date.ValueKind == JsonValueKind.Number ? date.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
				string albumArtists = Artists(data);
				string subtitle = year.Length > 0 && albumArtists.Length > 0 ? $"{year} • {albumArtists}" : year + albumArtists;
				return new Entity(EntityKind.Album, uri, Text(data, "name"), subtitle, TryPath(data, out JsonElement albumCover, "coverArt") ? Image(albumCover) : null, TimeSpan.Zero);
			case "Playlist":
				string owner = TryPath(data, out JsonElement ownerName, "ownerV2", "data", "name") ? ownerName.GetString() ?? string.Empty : string.Empty;
				string? image = TryPath(data, out JsonElement images, "images", "items") && images.GetArrayLength() > 0 ? Image(images[0]) : null;
				return new Entity(EntityKind.Playlist, uri, Text(data, "name"), owner.Length > 0 ? $"By {owner}" : "Playlist", image, TimeSpan.Zero) { Description = StripTags(Text(data, "description")) };
			case "Podcast":
				string publisher = TryPath(data, out JsonElement publisherName, "publisher", "name") ? publisherName.GetString() ?? string.Empty : string.Empty;
				return new Entity(EntityKind.Podcast, uri, Text(data, "name"), publisher, TryPath(data, out JsonElement podcastCover, "coverArt") ? Image(podcastCover) : null, TimeSpan.Zero);
			case "Episode":
				string show = TryPath(data, out JsonElement showName, "podcastV2", "data", "name") ? showName.GetString() ?? string.Empty : string.Empty;
				return new Entity(EntityKind.Episode, uri, Text(data, "name"), show, TryPath(data, out JsonElement episodeCover, "coverArt") ? Image(episodeCover) : null, TimeSpan.FromMilliseconds(TryPath(data, out JsonElement episodeDuration, "duration", "totalMilliseconds") ? episodeDuration.GetInt64() : 0));
			case "User":
				string? userImage = TryPath(data, out JsonElement userAvatar, "avatar") ? Image(userAvatar) : null;
				return new Entity(EntityKind.Profile, uri, Text(data, "displayName") is { Length: > 0 } display ? display : Text(data, "name"), "Profile", userImage, TimeSpan.Zero);
			case "Genre":
				return new Entity(EntityKind.Genre, uri, Text(data, "name"), string.Empty, TryPath(data, out JsonElement genreImage, "image") ? Image(genreImage) : null, TimeSpan.Zero);
			default:
				return null;
		}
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

	internal static string? Image(JsonElement image) {
		if (!image.TryGetProperty("sources", out JsonElement sources) || sources.ValueKind != JsonValueKind.Array || sources.GetArrayLength() == 0) return null;

		string? best = null;
		int bestWidth = int.MaxValue;

		foreach (JsonElement source in sources.EnumerateArray()) {
			int width = source.TryGetProperty("width", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 300;

			if (width < 150 || width >= bestWidth) continue;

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

	private static string? StripTags(ReadOnlySpan<char> html) {
		if (html.IsEmpty) return null;

		StringBuilder builder = new(html.Length);
		bool tag = false;

		foreach (char c in html) {
			if (c == '<') tag = true;
			else if (c == '>') tag = false;
			else if (!tag) builder.Append(c);
		}

		return System.Net.WebUtility.HtmlDecode(builder.ToString());
	}
}
