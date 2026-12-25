using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class ProfileQuery
{
	public static async Task<Entity?> FetchAsync(PathfinderClient client, CancellationToken cancellation) {
		using JsonDocument document = await client.QueryAsync("profileAttributes", "{}", cancellation);

		if (!document.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("me", out JsonElement me) || me.ValueKind != JsonValueKind.Object || !me.TryGetProperty("profile", out JsonElement profile) || profile.ValueKind != JsonValueKind.Object) return null;

		string uri = profile.TryGetProperty("uri", out JsonElement uriValue) ? uriValue.GetString() ?? string.Empty : string.Empty;
		string name = profile.TryGetProperty("name", out JsonElement nameValue) ? nameValue.GetString() ?? string.Empty : string.Empty;
		string? avatar = null;

		if (profile.TryGetProperty("avatar", out JsonElement image) && image.ValueKind == JsonValueKind.Object && image.TryGetProperty("sources", out JsonElement sources) && sources.ValueKind == JsonValueKind.Array && sources.GetArrayLength() > 0) {
			foreach (JsonElement source in sources.EnumerateArray()) {
				if (source.TryGetProperty("url", out JsonElement url)) avatar = url.GetString();
			}
		}

		return new Entity(EntityKind.Profile, uri, name, "Profile", avatar, TimeSpan.Zero);
	}
}
