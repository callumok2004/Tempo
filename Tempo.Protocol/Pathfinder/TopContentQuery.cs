using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class TopContentQuery
{
	private const string Variables = "{\"includeTopArtists\":true,\"topArtistsInput\":{\"offset\":0,\"limit\":10,\"sortBy\":\"AFFINITY\",\"timeRange\":\"SHORT_TERM\"},\"includeTopTracks\":true,\"topTracksInput\":{\"offset\":0,\"limit\":4,\"sortBy\":\"AFFINITY\",\"timeRange\":\"SHORT_TERM\"}}";

	public static async Task<(Entity[] Artists, Entity[] Tracks)> FetchAsync(PathfinderClient client, CancellationToken cancellation) {
		TopContent? profile = (await client.QueryAsync("userTopContent", Variables, PathfinderJson.Default.Mine, cancellation))?.Me?.Profile;
		return (Entities(profile?.TopArtists), Entities(profile?.TopTracks));
	}

	private static Entity[] Entities(Listing<Item>? top) {
		List<Entity> entities = [];

		foreach (Item? item in top?.Items ?? []) {
			if (SearchQuery.Parse(item?.Data ?? item) is { } entity) entities.Add(entity);
		}

		return [.. entities];
	}
}
