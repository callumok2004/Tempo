using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class TopContentQuery
{
	private const string Variables = "{\"includeTopArtists\":true,\"topArtistsInput\":{\"offset\":0,\"limit\":10,\"sortBy\":\"AFFINITY\",\"timeRange\":\"SHORT_TERM\"},\"includeTopTracks\":true,\"topTracksInput\":{\"offset\":0,\"limit\":4,\"sortBy\":\"AFFINITY\",\"timeRange\":\"SHORT_TERM\"}}";

	public static async Task<(Entity[] Artists, Entity[] Tracks)> FetchAsync(PathfinderClient client, CancellationToken cancellation) {
		using JsonDocument document = await client.QueryAsync("userTopContent", Variables, cancellation);

		if (!document.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("me", out JsonElement me) || me.ValueKind != JsonValueKind.Object || !me.TryGetProperty("profile", out JsonElement profile) || profile.ValueKind != JsonValueKind.Object) return ([], []);

		return (Items(profile, "topArtists"), Items(profile, "topTracks"));
	}

	private static Entity[] Items(JsonElement profile, string section) {
		if (!profile.TryGetProperty(section, out JsonElement top) || top.ValueKind != JsonValueKind.Object || !top.TryGetProperty("items", out JsonElement items) || items.ValueKind != JsonValueKind.Array) return [];

		List<Entity> entities = [];

		foreach (JsonElement item in items.EnumerateArray()) {
			JsonElement data = item.TryGetProperty("data", out JsonElement inner) ? inner : item;

			if (SearchQuery.Parse(data) is { } entity) entities.Add(entity);
		}

		return [.. entities];
	}
}
