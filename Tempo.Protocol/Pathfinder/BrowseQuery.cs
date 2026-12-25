using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;
using Tempo.Theming;

using static Tempo.Protocol.Pathfinder.HomeQuery;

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

	private static string Text(JsonElement element, params ReadOnlySpan<string> path) => TryPath(element, out JsonElement value, path) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

	private static int Number(JsonElement element, params ReadOnlySpan<string> path) => TryPath(element, out JsonElement value, path) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;

	private static string? Optional(string text) => text.Length > 0 ? text : null;

	public static async Task<BrowsePage> FetchAsync(PathfinderClient client, string uri, int offset, CancellationToken cancellation) {
		string variables = $"{{\"pagePagination\":{{\"offset\":{offset},\"limit\":{PageLimit}}},\"sectionPagination\":{{\"offset\":0,\"limit\":{PageLimit}}},\"uri\":{JsonSerializer.Serialize(PageUri(uri), PathfinderJson.Default.String)},\"browseEndUserIntegration\":\"INTEGRATION_DESKTOP\",\"includeEpisodeContentRatingsV2\":false}}";
		using JsonDocument document = await client.QueryAsync("browsePage", variables, cancellation);

		if (!TryPath(document.RootElement, out JsonElement browse, "data", "browse") || !TryPath(browse, out JsonElement items, "sections", "items")) {
			Log.Write($"Browse: unexpected response {Excerpt(document)}");
			throw new InvalidDataException("Spotify returned no page.");
		}

		int next = Number(browse, "sections", "pagingInfo", "nextOffset");
		bool single = offset == 0 && next == 0 && items.GetArrayLength() == 1;
		List<BrowseSection> sections = [];

		foreach (JsonElement section in items.EnumerateArray()) {
			string sectionUri = Text(section, "uri");
			string title = Text(section, "data", "title", "transformedLabel");
			string? subtitle = Optional(Text(section, "data", "subtitle", "transformedLabel"));

			if (single && await FetchSectionAsync(client, sectionUri, cancellation) is { Length: > 0 } all) {
				sections.Add(new BrowseSection(title, subtitle, all, BrowseSectionKind.Grid, all.Length));
				continue;
			}

			BrowseSectionKind? kind = Text(section, "data", "__typename") switch {
				"BrowseGenericSectionData" => BrowseSectionKind.Shelf,
				"BrowseGridSectionData" => BrowseSectionKind.Grid,
				"BrowseRelatedSectionData" => BrowseSectionKind.Links,
				_ => null,
			};

			if (kind is null || !TryPath(section, out JsonElement sectionItems, "sectionItems", "items")) continue;

			List<Entity> entities = [];
			Collect(sectionItems, entities);

			if (kind == BrowseSectionKind.Links) entities.RemoveAll(static entity => entity.Kind != EntityKind.Genre);

			if (entities.Count == 0) continue;

			string? more = kind switch {
				BrowseSectionKind.Shelf when sectionUri.StartsWith("spotify:section:", StringComparison.Ordinal) => sectionUri,
				BrowseSectionKind.Grid => Optional(Text(section, "targetLocation")),
				_ => null,
			};

			sections.Add(new BrowseSection(title, subtitle, [.. entities.DistinctBy(static entity => entity.Uri)], kind.Value, Number(section, "sectionItems", "totalCount"), more));
		}

		Color? tint = Color.TryParse(Text(browse, "header", "color", "hex"), out Color color) ? color : null;
		string? image = TryPath(browse, out JsonElement background, "header", "backgroundImage") ? SearchQuery.Image(background) : null;
		return new BrowsePage(Text(browse, "header", "title", "transformedLabel"), Optional(Text(browse, "header", "subtitle", "transformedLabel")), tint, image, [.. sections], next);
	}

	public static async Task<Entity[]> FetchSectionAsync(PathfinderClient client, string sectionUri, CancellationToken cancellation) {
		List<Entity> entities = [];
		int offset = 0;

		do {
			string variables = $"{{\"pagination\":{{\"offset\":{offset},\"limit\":{SectionLimit}}},\"uri\":{JsonSerializer.Serialize(sectionUri, PathfinderJson.Default.String)},\"browseEndUserIntegration\":\"INTEGRATION_DESKTOP\",\"includeEpisodeContentRatingsV2\":false}}";
			using JsonDocument document = await client.QueryAsync("browseSection", variables, cancellation);

			if (!TryPath(document.RootElement, out JsonElement section, "data", "browseSection") || !TryPath(section, out JsonElement items, "sectionItems", "items")) {
				Log.Write($"Browse: unexpected section response {Excerpt(document)}");
				break;
			}

			Collect(items, entities);
			int next = Number(section, "sectionItems", "pagingInfo", "nextOffset");
			offset = next > offset ? next : 0;
		} while (offset > 0);

		return [.. entities.DistinctBy(static entity => entity.Uri)];
	}

	private static void Collect(JsonElement items, List<Entity> entities) {
		foreach (JsonElement item in items.EnumerateArray()) {
			if (!TryPath(item, out JsonElement data, "content", "data")) continue;

			if (Text(data, "__typename") != "BrowseSectionContainer") {
				if (SearchQuery.Parse(data) is { Kind: not (EntityKind.Podcast or EntityKind.Episode) } entity) entities.Add(entity);

				continue;
			}

			string name = Text(data, "data", "cardRepresentation", "title", "transformedLabel");
			string? image = TryPath(data, out JsonElement artwork, "data", "cardRepresentation", "artwork") ? SearchQuery.Image(artwork) : null;

			if (name.Length > 0) entities.Add(new Entity(EntityKind.Genre, Text(item, "uri"), name, string.Empty, image, TimeSpan.Zero));
		}
	}
}
