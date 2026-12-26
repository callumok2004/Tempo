using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;

namespace Tempo.Protocol.Pathfinder;

public static class HomeQuery
{
	private const int PageSize = 50;

	private static string Zone => TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id, out string? iana) ? iana : "UTC";

	public static async Task<HomeSection[]> FetchAsync(PathfinderClient client, CancellationToken cancellation) {
		string variables = $"{{\"homeEndUserIntegration\":\"INTEGRATION_DESKTOP\",\"timeZone\":{JsonSerializer.Serialize(Zone, PathfinderJson.Default.String)},\"sp_t\":\"\",\"facet\":\"\",\"sectionItemsLimit\":10,\"includeEpisodeContentRatingsV2\":false,\"includeHomeChapterVideoCards\":false}}";
		HomeReply? reply = await client.QueryAsync("home", variables, PathfinderJson.Default.Home, cancellation);

		if (reply?.Home?.SectionContainer?.Sections?.Items is not { } sections) {
			Log.Write("Home: the response had no sections");
			return [];
		}

		List<HomeSection> result = [];
		HashSet<string> skipped = [];
		List<Entity>? baseline = null;
		List<string>? labels = null;

		foreach (Section? section in sections) {
			string type = section?.Data?.Typename ?? string.Empty;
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

			if (kind is null || section?.SectionItems is not { Items: not null } items) {
				skipped.Add(type);
				continue;
			}

			string title = section.Data?.Title?.TransformedLabel ?? section.Data?.Title?.Text ?? string.Empty;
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

			result.Add(new HomeSection(title, [.. entities.DistinctBy(static entity => entity.Uri)], kind.Value, section.Uri, items.TotalCount ?? entities.Count));
		}

		Log.Write($"Home: {string.Join(" | ", result.Select(static section => $"{section.Kind} {section.Title} ({section.Items.Length}/{section.Total})"))} || skipped: {string.Join(", ", skipped)}");
		return [.. result];
	}

	public static async Task<Entity[]> FetchSectionAsync(PathfinderClient client, string sectionUri, CancellationToken cancellation) {
		List<Entity> entities = [];
		int offset = 0;

		while (true) {
			string variables = $"{{\"uri\":{JsonSerializer.Serialize(sectionUri, PathfinderJson.Default.String)},\"homeEndUserIntegration\":\"INTEGRATION_DESKTOP\",\"timeZone\":{JsonSerializer.Serialize(Zone, PathfinderJson.Default.String)},\"sp_t\":\"\",\"sectionItemsOffset\":{offset},\"sectionItemsLimit\":{PageSize},\"includeEpisodeContentRatingsV2\":false,\"includeHomeChapterVideoCards\":false}}";
			HomeReply? reply = await client.QueryAsync("homeSection", variables, PathfinderJson.Default.Home, cancellation);

			if (reply?.HomeSections?.Sections is not [{ SectionItems: { Items: { } page } items }, ..]) {
				Log.Write($"Home: no items in {sectionUri}");
				break;
			}

			Collect(items, entities);
			offset += page.Length;

			if (page.Length == 0 || offset >= (items.TotalCount ?? 0)) break;
		}

		return [.. entities.DistinctBy(static entity => entity.Uri)];
	}

	private static void Collect(Listing<Entry> items, List<Entity> entities) {
		foreach (Entry? item in items.Items ?? []) {
			if (SearchQuery.Parse(item?.Content?.Data) is { Kind: not (EntityKind.Podcast or EntityKind.Episode) } entity) entities.Add(entity);
		}
	}
}
