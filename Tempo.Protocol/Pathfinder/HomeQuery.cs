using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;

namespace Tempo.Protocol.Pathfinder;

public static class HomeQuery
{
	private const int PageSize = 50;

	private static string Zone => TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out string? iana) ? iana : "UTC";

	internal static string Excerpt(JsonDocument document) {
		string text = document.RootElement.GetRawText();
		return text[..Math.Min(text.Length, 300)];
	}

	public static async Task<HomeSection[]> FetchAsync(PathfinderClient client, CancellationToken cancellation) {
		string variables = $"{{\"homeEndUserIntegration\":\"INTEGRATION_DESKTOP\",\"timeZone\":{JsonSerializer.Serialize(Zone, PathfinderJson.Default.String)},\"sp_t\":\"\",\"facet\":\"\",\"sectionItemsLimit\":10,\"includeEpisodeContentRatingsV2\":false,\"includeHomeChapterVideoCards\":false}}";
		using JsonDocument document = await client.QueryAsync("home", variables, cancellation);

		if (!TryPath(document.RootElement, out JsonElement sections, "data", "home", "sectionContainer", "sections", "items")) {
			Log.Write($"Home: unexpected response {Excerpt(document)}");
			return [];
		}

		List<HomeSection> result = [];
		HashSet<string> skipped = [];
		List<Entity>? baseline = null;
		List<string>? labels = null;

		foreach (JsonElement section in sections.EnumerateArray()) {
			string type = TryPath(section, out JsonElement typename, "data", "__typename") ? typename.GetString() ?? string.Empty : string.Empty;
			HomeSectionKind? kind = type switch {
				"HomeShortsSectionData" => HomeSectionKind.Shortcuts,
				"HomeFeedBaselineSectionData" => HomeSectionKind.Baseline,
				"HomeGenericSectionData" or "HomeRecentlyPlayedSectionData" or "HomeGridSectionData" or "HomeYourDJSectionData" => HomeSectionKind.Shelf,
				"HomeSpotlightSectionData" or "HomeNativeAdsSectionData" or "HomePromotionSectionData" => HomeSectionKind.Spotlight,
				_ => null,
			};

			if (kind != HomeSectionKind.Baseline) {
				baseline = null;
				labels = null;
			}

			if (kind is null || !TryPath(section, out JsonElement items, "sectionItems", "items")) {
				skipped.Add(type);
				continue;
			}

			string title = TryPath(section, out JsonElement text, "data", "title", "transformedLabel") || TryPath(section, out text, "data", "title", "text") ? text.GetString() ?? string.Empty : string.Empty;
			List<Entity> entities = [];
			Collect(items, entities);

			if (entities.Count == 0) {
				skipped.Add($"{type}:{title}");
				continue;
			}

			if (kind == HomeSectionKind.Baseline) {
				if (baseline is null) {
					baseline = [];
					labels = [];
					result.Add(new HomeSection(string.Empty, [], HomeSectionKind.Baseline));
				}

				baseline.AddRange(entities);
				labels!.AddRange(Enumerable.Repeat(title, entities.Count));
				result[^1] = result[^1] with { Items = [.. baseline], Labels = [.. labels] };
				continue;
			}

			if (kind == HomeSectionKind.Shelf && title.Length == 0) continue;

			int total = TryPath(section, out JsonElement count, "sectionItems", "totalCount") && count.ValueKind == JsonValueKind.Number ? count.GetInt32() : entities.Count;
			string? uri = TryPath(section, out JsonElement sectionUri, "uri") ? sectionUri.GetString() : null;
			result.Add(new HomeSection(title, [.. entities.DistinctBy(static entity => entity.Uri)], kind.Value, uri, total));
		}

		Log.Write($"Home: {string.Join(" | ", result.Select(static section => $"{section.Kind} {section.Title} ({section.Items.Length}/{section.Total})"))} || skipped: {string.Join(", ", skipped)}");
		return [.. result];
	}

	public static async Task<Entity[]> FetchSectionAsync(PathfinderClient client, string sectionUri, CancellationToken cancellation) {
		List<Entity> entities = [];
		int offset = 0;

		while (true) {
			string variables = $"{{\"uri\":{JsonSerializer.Serialize(sectionUri, PathfinderJson.Default.String)},\"homeEndUserIntegration\":\"INTEGRATION_DESKTOP\",\"timeZone\":{JsonSerializer.Serialize(Zone, PathfinderJson.Default.String)},\"sp_t\":\"\",\"sectionItemsOffset\":{offset},\"sectionItemsLimit\":{PageSize},\"includeEpisodeContentRatingsV2\":false,\"includeHomeChapterVideoCards\":false}}";
			using JsonDocument document = await client.QueryAsync("homeSection", variables, cancellation);

			if (!TryPath(document.RootElement, out JsonElement sections, "data", "homeSections", "sections") || sections.ValueKind != JsonValueKind.Array || sections.GetArrayLength() == 0 || !TryPath(sections[0], out JsonElement items, "sectionItems", "items")) {
				Log.Write($"Home: unexpected section response {Excerpt(document)}");
				break;
			}

			Collect(items, entities);
			offset += items.GetArrayLength();
			int total = TryPath(sections[0], out JsonElement count, "sectionItems", "totalCount") && count.ValueKind == JsonValueKind.Number ? count.GetInt32() : 0;

			if (items.GetArrayLength() == 0 || offset >= total) break;
		}

		return [.. entities.DistinctBy(static entity => entity.Uri)];
	}

	private static void Collect(JsonElement items, List<Entity> entities) {
		foreach (JsonElement item in items.EnumerateArray()) {
			if (TryPath(item, out JsonElement data, "content", "data") && SearchQuery.Parse(data) is { Kind: not (EntityKind.Podcast or EntityKind.Episode) } entity) entities.Add(entity);
		}
	}

	internal static bool TryPath(JsonElement element, out JsonElement result, params ReadOnlySpan<string> path) {
		result = element;

		foreach (string segment in path) {
			if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(segment, out result) || result.ValueKind == JsonValueKind.Null) return false;
		}

		return true;
	}
}
