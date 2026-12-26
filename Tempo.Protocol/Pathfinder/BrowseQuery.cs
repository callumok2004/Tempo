using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;
using Tempo.Theming;

namespace Tempo.Protocol.Pathfinder;

public static class BrowseQuery
{
	private const int IdLength = 22;
	private const int PageLimit = 10;
	private const int SectionLimit = 20;

	private static string PageUri(ReadOnlySpan<char> uri) {
		ReadOnlySpan<char> id = uri[(uri.LastIndexOf(':') + 1)..];
		return id.Length == IdLength ? $"spotify:page:{id}" : $"spotify:genre:{id}";
	}

	private static string? Optional(string? text) => text is { Length: > 0 } ? text : null;

	public static async Task<BrowsePage> FetchAsync(PathfinderClient client, string uri, int offset, CancellationToken cancellation) {
		string variables = $"{{\"pagePagination\":{{\"offset\":{offset},\"limit\":{PageLimit}}},\"sectionPagination\":{{\"offset\":0,\"limit\":{PageLimit}}},\"uri\":{JsonSerializer.Serialize(PageUri(uri), PathfinderJson.Default.String)},\"browseEndUserIntegration\":\"INTEGRATION_DESKTOP\",\"includeEpisodeContentRatingsV2\":false}}";
		BrowseReply? reply = await client.QueryAsync("browsePage", variables, PathfinderJson.Default.Browse, cancellation);

		if (reply?.Browse is not { Sections.Items: { } items } browse) throw new InvalidDataException("Spotify returned no page.");

		int next = browse.Sections.PagingInfo?.NextOffset ?? 0;
		bool single = offset == 0 && next == 0 && items.Length == 1;
		List<BrowseSection> sections = [];

		foreach (Section? section in items) {
			if (section is null) continue;

			string sectionUri = section.Uri ?? string.Empty;
			string title = section.Data?.Title?.TransformedLabel ?? string.Empty;
			string? subtitle = Optional(section.Data?.Subtitle?.TransformedLabel);

			if (single && await FetchSectionAsync(client, sectionUri, cancellation) is { Length: > 0 } all) {
				sections.Add(new BrowseSection(title, subtitle, all, BrowseSectionKind.Grid, all.Length));
				continue;
			}

			BrowseSectionKind? kind = section.Data?.Typename switch {
				"BrowseGenericSectionData" => BrowseSectionKind.Shelf,
				"BrowseGridSectionData" => BrowseSectionKind.Grid,
				"BrowseRelatedSectionData" => BrowseSectionKind.Links,
				_ => null,
			};

			if (kind is null) continue;

			List<Entity> entities = [];
			Collect(section.SectionItems, entities);

			if (kind == BrowseSectionKind.Links) entities.RemoveAll(static entity => entity.Kind != EntityKind.Genre);

			if (entities.Count == 0) continue;

			string? more = kind switch {
				BrowseSectionKind.Shelf when sectionUri.StartsWith("spotify:section:", StringComparison.Ordinal) => sectionUri,
				BrowseSectionKind.Grid => Optional(section.TargetLocation),
				_ => null,
			};

			sections.Add(new BrowseSection(title, subtitle, [.. entities.DistinctBy(static entity => entity.Uri)], kind.Value, section.SectionItems?.TotalCount ?? 0, more));
		}

		Color? tint = Color.TryParse(browse.Header?.Color?.Hex ?? string.Empty, out Color color) ? color : null;
		return new BrowsePage(browse.Header?.Title?.TransformedLabel ?? string.Empty, Optional(browse.Header?.Subtitle?.TransformedLabel), tint, browse.Header?.BackgroundImage?.Smallest(SearchQuery.CardWidth), [.. sections], next);
	}

	public static async Task<Entity[]> FetchSectionAsync(PathfinderClient client, string sectionUri, CancellationToken cancellation) {
		List<Entity> entities = [];
		int offset = 0;

		do {
			string variables = $"{{\"pagination\":{{\"offset\":{offset},\"limit\":{SectionLimit}}},\"uri\":{JsonSerializer.Serialize(sectionUri, PathfinderJson.Default.String)},\"browseEndUserIntegration\":\"INTEGRATION_DESKTOP\",\"includeEpisodeContentRatingsV2\":false}}";
			Listing<Entry>? items = (await client.QueryAsync("browseSection", variables, PathfinderJson.Default.Browse, cancellation))?.BrowseSection?.SectionItems;

			if (items?.Items is null) {
				Log.Write($"Browse: no items in {sectionUri}");
				break;
			}

			Collect(items, entities);
			int next = items.PagingInfo?.NextOffset ?? 0;
			offset = next > offset ? next : 0;
		} while (offset > 0);

		return [.. entities.DistinctBy(static entity => entity.Uri)];
	}

	private static void Collect(Listing<Entry>? listing, List<Entity> entities) {
		foreach (Entry? entry in listing?.Items ?? []) {
			if (entry?.Content?.Data is not { } data) continue;

			if (data.Typename != "BrowseSectionContainer") {
				if (SearchQuery.Parse(data) is { Kind: not (EntityKind.Podcast or EntityKind.Episode) } entity) entities.Add(entity);

				continue;
			}

			Card? card = data.Data?.CardRepresentation;

			if (card?.Title?.TransformedLabel is { Length: > 0 } name) entities.Add(new Entity(EntityKind.Genre, entry.Uri ?? string.Empty, name, string.Empty, card.Artwork?.Smallest(SearchQuery.CardWidth), TimeSpan.Zero));
		}
	}
}
