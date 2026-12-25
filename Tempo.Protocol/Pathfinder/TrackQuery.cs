using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class TrackQuery
{
	public static async Task<TrackPage> FetchAsync(PathfinderClient client, string uri, CancellationToken cancellation) {
		string term = JsonSerializer.Serialize(uri, PathfinderJson.Default.String);
		using JsonDocument document = await client.QueryAsync("getTrack", $"{{\"uri\":{term}}}", cancellation);

		if (!document.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("trackUnion", out JsonElement track) || Text(track, "name").Length == 0) throw new InvalidDataException("Song not found.");

		List<string> uris = [];
		List<string> names = [];
		string? artistImage = null;

		foreach (string group in (ReadOnlySpan<string>)["firstArtist", "otherArtists"]) {
			if (!track.TryGetProperty(group, out JsonElement artists) || artists.ValueKind != JsonValueKind.Object || !artists.TryGetProperty("items", out JsonElement items) || items.ValueKind != JsonValueKind.Array) continue;

			foreach (JsonElement artist in items.EnumerateArray()) {
				uris.Add(Text(artist, "uri"));
				names.Add(artist.TryGetProperty("profile", out JsonElement profile) ? Text(profile, "name") : string.Empty);

				if (artistImage is null && artist.TryGetProperty("visuals", out JsonElement visuals) && visuals.ValueKind == JsonValueKind.Object && visuals.TryGetProperty("avatarImage", out JsonElement avatar)) artistImage = Source(avatar, false);
			}
		}

		string? cover = null;
		string? albumUri = null;
		string? albumName = null;
		string year = string.Empty;

		if (track.TryGetProperty("albumOfTrack", out JsonElement album) && album.ValueKind == JsonValueKind.Object) {
			albumUri = Text(album, "uri");
			albumName = Text(album, "name");
			cover = album.TryGetProperty("coverArt", out JsonElement art) ? Source(art, true) : null;

			if (album.TryGetProperty("date", out JsonElement date) && Text(date, "isoString") is { Length: >= 4 } isoDate) year = isoDate[..4];
			else if (date.ValueKind == JsonValueKind.Object && date.TryGetProperty("year", out JsonElement value) && value.ValueKind == JsonValueKind.Number) year = value.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture);
		}

		long milliseconds = track.TryGetProperty("duration", out JsonElement duration) && duration.ValueKind == JsonValueKind.Object && duration.TryGetProperty("totalMilliseconds", out JsonElement total) ? total.GetInt64() : 0;
		long plays = track.TryGetProperty("playcount", out JsonElement count) && long.TryParse(count.ValueKind == JsonValueKind.String ? count.GetString() : count.GetRawText(), out long parsed) ? parsed : 0;
		bool explicitContent = track.TryGetProperty("contentRating", out JsonElement rating) && Text(rating, "label") == "EXPLICIT";

		Entity entity = new(EntityKind.Track, uri, Text(track, "name"), string.Join(", ", names), cover, TimeSpan.FromMilliseconds(milliseconds), albumName) { ArtistUris = [.. uris], ArtistNames = [.. names], AlbumUri = albumUri };
		return new TrackPage(entity, cover, year, plays, explicitContent, albumName, artistImage);
	}

	private static string? Source(JsonElement image, bool largest) {
		if (image.ValueKind != JsonValueKind.Object || !image.TryGetProperty("sources", out JsonElement sources) || sources.ValueKind != JsonValueKind.Array || sources.GetArrayLength() == 0) return null;

		string? best = null;
		int bestWidth = largest ? 0 : int.MaxValue;

		foreach (JsonElement source in sources.EnumerateArray()) {
			int width = source.TryGetProperty("width", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 300;

			if (largest ? width <= bestWidth : width >= bestWidth || width < 150) continue;

			bestWidth = width;
			best = Text(source, "url");
		}

		return best ?? Text(sources[0], "url");
	}

	private static string Text(JsonElement element, string property) =>
		element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
}
