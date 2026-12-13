using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;

namespace Tempo.Protocol.Pathfinder;

public static class HomeQuery
{
	public static async Task<HomeSection[]> FetchAsync(PathfinderClient client, CancellationToken cancellation) {
		string zone = TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out string? iana) ? iana : "UTC";
		string variables = $"{{\"homeEndUserIntegration\":\"INTEGRATION_WEB_PLAYER\",\"timeZone\":{JsonSerializer.Serialize(zone, PathfinderJson.Default.String)},\"sp_t\":\"\",\"facet\":\"\",\"sectionItemsLimit\":10,\"includeEpisodeContentRatingsV2\":false,\"includeHomeChapterVideoCards\":false}}";
		using JsonDocument document = await client.QueryAsync("home", variables, cancellation);

		if (!TryPath(document.RootElement, out JsonElement sections, "data", "home", "sectionContainer", "sections", "items")) {
			Log.Write($"Home: unexpected response {document.RootElement.GetRawText()[..Math.Min(document.RootElement.GetRawText().Length, 300)]}");
			return [];
		}

		List<HomeSection> result = [];

		foreach (JsonElement section in sections.EnumerateArray()) {
			string title = TryPath(section, out JsonElement text, "data", "title", "transformedLabel") || TryPath(section, out text, "data", "title", "text") ? text.GetString() ?? string.Empty : string.Empty;

			if (title.Length == 0 || !TryPath(section, out JsonElement items, "sectionItems", "items")) continue;

			List<Entity> entities = [];

			Collect(items, entities);

			if (TryPath(section, out JsonElement total, "sectionItems", "totalCount") && total.ValueKind == JsonValueKind.Number && total.GetInt32() > items.GetArrayLength() && TryPath(section, out JsonElement uri, "uri") && uri.GetString() is { Length: > 0 } sectionUri) await ExpandAsync(client, zone, sectionUri, total.GetInt32(), entities, cancellation);

			if (entities.Count > 0) result.Add(new HomeSection(title, [.. entities.DistinctBy(static entity => entity.Uri)]));
		}

		return [.. result];
	}

	private static void Collect(JsonElement items, List<Entity> entities) {
		foreach (JsonElement item in items.EnumerateArray()) {
			if (TryPath(item, out JsonElement data, "content", "data") && SearchQuery.Parse(data) is { } entity) entities.Add(entity);
		}
	}

	private static async Task ExpandAsync(PathfinderClient client, string zone, string sectionUri, int total, List<Entity> entities, CancellationToken cancellation) {
		string variables = $"{{\"uri\":{JsonSerializer.Serialize(sectionUri, PathfinderJson.Default.String)},\"homeEndUserIntegration\":\"INTEGRATION_WEB_PLAYER\",\"timeZone\":{JsonSerializer.Serialize(zone, PathfinderJson.Default.String)},\"sp_t\":\"\",\"sectionItemsOffset\":0,\"sectionItemsLimit\":{Math.Min(total, 50)},\"includeEpisodeContentRatingsV2\":false,\"includeHomeChapterVideoCards\":false}}";

		try {
			using JsonDocument document = await client.QueryAsync("homeSection", variables, cancellation);

			if (!TryPath(document.RootElement, out JsonElement items, "data", "homeSections", "sections") || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() == 0 || !TryPath(items[0], out items, "sectionItems", "items")) {
				Log.Write($"Home: unexpected section response {document.RootElement.GetRawText()[..Math.Min(document.RootElement.GetRawText().Length, 300)]}");
				return;
			}

			entities.Clear();
			Collect(items, entities);
		}
		catch (Exception exception) when (exception is HttpRequestException or InvalidDataException or JsonException) {
			Log.Write($"Home: section {sectionUri} failed: {exception.Message}");
		}
	}

	private static bool TryPath(JsonElement element, out JsonElement result, params ReadOnlySpan<string> path) {
		result = element;

		foreach (string segment in path) {
			if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(segment, out result) || result.ValueKind == JsonValueKind.Null) return false;
		}

		return true;
	}
}
