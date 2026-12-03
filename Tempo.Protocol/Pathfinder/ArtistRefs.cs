using System.Text.Json;

namespace Tempo.Protocol.Pathfinder;

public static class ArtistRefs
{
	public static (string[] Uris, string[] Names) Read(JsonElement data) {
		if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("artists", out JsonElement artists) || artists.ValueKind != JsonValueKind.Object || !artists.TryGetProperty("items", out JsonElement items) || items.ValueKind != JsonValueKind.Array) return ([], []);

		List<string> uris = [];
		List<string> names = [];

		foreach (JsonElement artist in items.EnumerateArray()) {
			if (artist.ValueKind != JsonValueKind.Object || !artist.TryGetProperty("profile", out JsonElement profile) || !profile.TryGetProperty("name", out JsonElement name)) continue;

			names.Add(name.GetString() ?? string.Empty);
			uris.Add(artist.TryGetProperty("uri", out JsonElement uri) ? uri.GetString() ?? string.Empty : string.Empty);
		}

		return ([.. uris], [.. names]);
	}

	public static string? AlbumUri(JsonElement data) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty("albumOfTrack", out JsonElement album) && album.ValueKind == JsonValueKind.Object && album.TryGetProperty("uri", out JsonElement uri) ? uri.GetString() : null;
}
