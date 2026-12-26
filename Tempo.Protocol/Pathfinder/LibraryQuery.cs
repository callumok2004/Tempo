using System.Text;
using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class LibraryQuery
{
	private const int ThumbnailWidth = 60;

	public static async Task<LibraryPage> FetchAsync(PathfinderClient client, string[] filters, string? sortOrder, int offset, int limit, CancellationToken cancellation) {
		MeReply? reply = await client.QueryAsync("libraryV3", Variables(filters, sortOrder, offset, limit), PathfinderJson.Default.Mine, cancellation);

		if (reply?.Me?.LibraryV3 is not { } library) throw new InvalidDataException("Spotify returned no library.");

		if (library.Typename is { } type && type.EndsWith("Error", StringComparison.Ordinal)) {
			bool badSort = type == "LibraryInvalidSortOrderIdError" && sortOrder is not null;
			bool badFilter = type == "LibraryInvalidFilterIdError" && filters.Length > 0;

			if (!badSort && !badFilter) throw new InvalidDataException(type);

			return await FetchAsync(client, badFilter ? [] : filters, badSort ? null : sortOrder, offset, limit, cancellation);
		}

		List<LibraryItem> items = [];

		foreach (Entry? entry in library.Items ?? []) {
			if (entry?.Item is { Data: { } data } hit && Parse(data, data.Uri ?? hit.RawUri ?? string.Empty, entry.Pinned == true) is { } item) items.Add(item);
		}

		return new LibraryPage([.. items], Options(library.AvailableFilters), Options(library.AvailableSortOrders), library.SelectedSortOrder?.Id, library.TotalCount ?? 0);
	}

	private static string Variables(string[] filters, string? sortOrder, int offset, int limit) {
		StringBuilder builder = new("{\"filters\":[");

		for (int i = 0; i < filters.Length; i++) {
			if (i > 0) builder.Append(',');

			builder.Append(JsonSerializer.Serialize(filters[i], PathfinderJson.Default.String));
		}

		builder.Append("],\"order\":");
		builder.Append(sortOrder is null ? "null" : JsonSerializer.Serialize(sortOrder, PathfinderJson.Default.String));
		builder.Append(",\"textFilter\":\"\",\"features\":[\"LIKED_SONGS\",\"YOUR_EPISODES_V2\",\"PRERELEASES\",\"PRERELEASES_V2\",\"EVENTS\"],\"limit\":");
		builder.Append(limit);
		builder.Append(",\"offset\":");
		builder.Append(offset);
		builder.Append(",\"flatten\":false,\"expandedFolders\":[],\"folderUri\":null,\"includeFoldersWhenFlattening\":true}");
		return builder.ToString();
	}

	private static LibraryOption[] Options(Choice?[]? choices) {
		List<LibraryOption> options = [];

		foreach (Choice? choice in choices ?? []) {
			if (choice?.Id is { } id && id != "Writable") options.Add(new LibraryOption(id, choice.Name ?? string.Empty));
		}

		return [.. options];
	}

	private static LibraryItem? Parse(Item data, string uri, bool pinned) => data.Typename switch {
		"Playlist" => new LibraryItem(uri, data.Name ?? string.Empty, data.OwnerV2?.Data?.Name ?? string.Empty, data.Images?.Items is [{ } first, ..] ? first.Smallest(ThumbnailWidth) : null, LibraryKind.Playlist, pinned),
		"Album" => new LibraryItem(uri, data.Name ?? string.Empty, string.Join(", ", ArtistRefs.Read(data.Artists).Names), data.CoverArt?.Smallest(ThumbnailWidth), LibraryKind.Album, pinned),
		"Artist" => new LibraryItem(uri, data.Profile?.Name ?? string.Empty, "Artist", data.Visuals?.AvatarImage?.Smallest(ThumbnailWidth), LibraryKind.Artist, pinned),
		"Folder" => new LibraryItem(uri, data.Name ?? string.Empty, data.PlaylistCount == 1 ? "1 playlist" : $"{data.PlaylistCount ?? 0} playlists", null, LibraryKind.Folder, pinned),
		"PseudoPlaylist" => PseudoPlaylist(data, uri, pinned),
		_ => null,
	};

	private static LibraryItem PseudoPlaylist(Item data, string uri, bool pinned) {
		int count = data.Count ?? 0;
		bool local = uri.Contains("local", StringComparison.OrdinalIgnoreCase);
		string subtitle = local ? $"{count} tracks" : $"Playlist • {count} songs";
		return new LibraryItem(uri, data.Name ?? string.Empty, subtitle, data.Image?.Smallest(ThumbnailWidth), local ? LibraryKind.LocalFiles : LibraryKind.LikedSongs, pinned);
	}
}
