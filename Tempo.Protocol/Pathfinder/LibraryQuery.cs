using System.Text;
using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class LibraryQuery
{
	public static async Task<LibraryPage> FetchAsync(PathfinderClient client, string[] filters, string? sortOrder, int offset, int limit, CancellationToken cancellation) {
		using JsonDocument document = await client.QueryAsync("libraryV3", Variables(filters, sortOrder, offset, limit), cancellation);

		JsonElement library = document.RootElement.GetProperty("data").GetProperty("me").GetProperty("libraryV3");

		if (Text(library, "__typename") is { } type && type.EndsWith("Error", StringComparison.Ordinal)) {
			bool badSort = type == "LibraryInvalidSortOrderIdError" && sortOrder is not null;
			bool badFilter = type == "LibraryInvalidFilterIdError" && filters.Length > 0;

			if (!badSort && !badFilter) throw new InvalidDataException(type);

			return await FetchAsync(client, badFilter ? [] : filters, badSort ? null : sortOrder, offset, limit, cancellation);
		}
		int total = library.TryGetProperty("totalCount", out JsonElement count) ? count.GetInt32() : 0;
		string? selectedSort = library.TryGetProperty("selectedSortOrder", out JsonElement selected) && selected.ValueKind == JsonValueKind.Object ? selected.GetProperty("id").GetString() : null;
		List<LibraryItem> items = [];

		if (library.TryGetProperty("items", out JsonElement list)) {
			foreach (JsonElement entry in list.EnumerateArray()) {
				if (Item(entry) is { } item) items.Add(item);
			}
		}

		return new LibraryPage([.. items], Options(library, "availableFilters"), Options(library, "availableSortOrders"), selectedSort, total);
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

	private static LibraryOption[] Options(JsonElement library, string property) {
		if (!library.TryGetProperty(property, out JsonElement list)) return [];

		List<LibraryOption> options = [];

		foreach (JsonElement option in list.EnumerateArray()) {
			if (option.GetProperty("id").ValueEquals("Writable")) continue;

			options.Add(new LibraryOption(option.GetProperty("id").GetString() ?? string.Empty, option.GetProperty("name").GetString() ?? string.Empty));
		}

		return [.. options];
	}

	private static LibraryItem? Item(JsonElement entry) {
		if (!entry.TryGetProperty("item", out JsonElement wrapper)) return null;

		bool pinned = entry.TryGetProperty("pinned", out JsonElement pin) && pin.ValueKind == JsonValueKind.True;
		string? wrapperUri = wrapper.TryGetProperty("_uri", out JsonElement raw) ? raw.GetString() : null;

		if (!wrapper.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object) return null;

		string uri = Text(data, "uri") ?? wrapperUri ?? string.Empty;

		return Text(data, "__typename") switch {
			"Playlist" => new LibraryItem(uri, Text(data, "name") ?? string.Empty, Owner(data), FirstImage(data, "images"), LibraryKind.Playlist, pinned),
			"Album" => new LibraryItem(uri, Text(data, "name") ?? string.Empty, Artists(data), Sources(data, "coverArt"), LibraryKind.Album, pinned),
			"Artist" => new LibraryItem(uri, data.TryGetProperty("profile", out JsonElement profile) ? Text(profile, "name") ?? string.Empty : string.Empty, "Artist", data.TryGetProperty("visuals", out JsonElement visuals) ? Sources(visuals, "avatarImage") : null, LibraryKind.Artist, pinned),
			"Folder" => new LibraryItem(uri, Text(data, "name") ?? string.Empty, Folder(data), null, LibraryKind.Folder, pinned),
			"PseudoPlaylist" => PseudoPlaylist(data, uri, pinned),
			_ => null,
		};
	}

	private static LibraryItem PseudoPlaylist(JsonElement data, string uri, bool pinned) {
		int count = data.TryGetProperty("count", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;
		bool local = uri.Contains("local", StringComparison.OrdinalIgnoreCase);
		string subtitle = local ? $"{count} tracks" : $"Playlist • {count} songs";
		return new LibraryItem(uri, Text(data, "name") ?? string.Empty, subtitle, Sources(data, "image"), local ? LibraryKind.LocalFiles : LibraryKind.LikedSongs, pinned);
	}

	private static string Owner(JsonElement data) =>
		data.TryGetProperty("ownerV2", out JsonElement owner) && owner.TryGetProperty("data", out JsonElement user) ? Text(user, "name") ?? string.Empty : string.Empty;

	private static string Artists(JsonElement data) {
		if (!data.TryGetProperty("artists", out JsonElement artists) || !artists.TryGetProperty("items", out JsonElement items)) return string.Empty;

		StringBuilder builder = new();

		foreach (JsonElement artist in items.EnumerateArray()) {
			if (!artist.TryGetProperty("profile", out JsonElement profile) || Text(profile, "name") is not { } name) continue;

			if (builder.Length > 0) builder.Append(", ");

			builder.Append(name);
		}

		return builder.ToString();
	}

	private static string Folder(JsonElement data) {
		int playlists = data.TryGetProperty("playlistCount", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 0;
		return playlists == 1 ? "1 playlist" : $"{playlists} playlists";
	}

	private static string? FirstImage(JsonElement data, string property) {
		if (!data.TryGetProperty(property, out JsonElement images) || !images.TryGetProperty("items", out JsonElement items) || items.GetArrayLength() == 0) return null;

		return Sources(items[0], null);
	}

	private static string? Sources(JsonElement element, string? property) {
		if (property is not null && (!element.TryGetProperty(property, out element) || element.ValueKind != JsonValueKind.Object)) return null;

		if (!element.TryGetProperty("sources", out JsonElement sources) || sources.GetArrayLength() == 0) return null;

		string? best = null;
		int bestWidth = int.MaxValue;

		foreach (JsonElement source in sources.EnumerateArray()) {
			int width = source.TryGetProperty("width", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 300;

			if (width < 60 || width >= bestWidth) continue;

			bestWidth = width;
			best = Text(source, "url");
		}

		return best ?? Text(sources[0], "url");
	}

	private static string? Text(JsonElement element, string property) =>
		element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
