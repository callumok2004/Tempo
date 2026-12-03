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

			foreach (JsonElement item in items.EnumerateArray()) {
				if (TryPath(item, out JsonElement data, "content", "data") && SearchQuery.Parse(data) is { } entity) entities.Add(entity);
			}

			if (entities.Count > 0) result.Add(new HomeSection(title, [.. entities]));
		}

		return [.. result];
	}

	private static bool TryPath(JsonElement element, out JsonElement result, params ReadOnlySpan<string> path) {
		result = element;

		foreach (string segment in path) {
			if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(segment, out result) || result.ValueKind == JsonValueKind.Null) return false;
		}

		return true;
	}
}
