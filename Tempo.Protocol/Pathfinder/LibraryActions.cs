using System.Text;
using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;

namespace Tempo.Protocol.Pathfinder;

public static class LibraryActions
{
	public static async Task SaveAsync(PathfinderClient client, string[] uris, CancellationToken cancellation) {
		using JsonDocument document = await client.QueryAsync("addToLibrary", $"{{\"libraryItemUris\":{UriArray(uris)},\"interactionId\":null}}", cancellation);
		ThrowOnErrors(document);
	}

	public static async Task RemoveAsync(PathfinderClient client, string[] uris, CancellationToken cancellation) {
		using JsonDocument document = await client.QueryAsync("removeFromLibrary", $"{{\"libraryItemUris\":{UriArray(uris)}}}", cancellation);
		ThrowOnErrors(document);
	}

	private static void ThrowOnErrors(JsonDocument document) {
		if (document.RootElement.TryGetProperty("errors", out JsonElement errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0) throw new InvalidOperationException(errors[0].TryGetProperty("message", out JsonElement message) ? message.GetString() : "Spotify rejected the change.");
	}

	public static async Task PinAsync(PathfinderClient client, string uri, bool pinned, CancellationToken cancellation) {
		string item = JsonSerializer.Serialize(uri, PathfinderJson.Default.String);
		using JsonDocument document = await client.QueryAsync(pinned ? "pinLibraryItem" : "unpinLibraryItem", $"{{\"pinnableItemUri\":{item}}}", cancellation);

		ThrowOnErrors(document);

		if (document.RootElement.TryGetProperty("data", out JsonElement data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("pinItemInLibrary", out JsonElement result) && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("__typename", out JsonElement type) && type.GetString() is { } name && name.EndsWith("Error", StringComparison.Ordinal)) throw new InvalidOperationException(name);
	}

	public static async Task<bool[]> AreSavedAsync(PathfinderClient client, string[] uris, CancellationToken cancellation) {
		using JsonDocument document = await client.QueryAsync("areEntitiesInLibrary", $"{{\"uris\":{UriArray(uris)}}}", cancellation);
		bool[] saved = new bool[uris.Length];
		Dictionary<string, bool> found = [];
		Collect(document.RootElement, found);

		for (int i = 0; i < uris.Length; i++) saved[i] = found.TryGetValue(uris[i], out bool value) && value;

		return saved;
	}

	public static async Task<LibraryOption[]> EditablePlaylistsAsync(PathfinderClient client, string itemUri, CancellationToken cancellation) {
		using JsonDocument document = await client.QueryAsync("editablePlaylists", $"{{\"offset\":0,\"limit\":200,\"textFilter\":\"\",\"folderUri\":null,\"uris\":{UriArray([itemUri])}}}", cancellation);
		List<LibraryOption> playlists = [];
		Playlists(document.RootElement, playlists);

		if (playlists.Count == 0) {
			string text = document.RootElement.GetRawText();
			Log.Write($"editablePlaylists returned no playlists: {text[..Math.Min(text.Length, 400)]}");
		}

		return [.. playlists.DistinctBy(static playlist => playlist.Id)];
	}

	public static async Task AddToPlaylistAsync(PathfinderClient client, string playlistUri, string[] uris, CancellationToken cancellation) {
		string playlist = JsonSerializer.Serialize(playlistUri, PathfinderJson.Default.String);
		using JsonDocument document = await client.QueryAsync("addToPlaylist", $"{{\"playlistUri\":{playlist},\"playlistItemUris\":{UriArray(uris)},\"newPosition\":{{\"moveType\":\"BOTTOM_OF_PLAYLIST\",\"fromUid\":null}},\"interactionId\":null}}", cancellation);
		ThrowOnErrors(document);
	}

	private static string UriArray(string[] uris) {
		StringBuilder builder = new("[");

		for (int i = 0; i < uris.Length; i++) {
			if (i > 0) builder.Append(',');

			builder.Append(JsonSerializer.Serialize(uris[i], PathfinderJson.Default.String));
		}

		return builder.Append(']').ToString();
	}

	private static void Collect(JsonElement element, Dictionary<string, bool> found) {
		if (element.ValueKind == JsonValueKind.Array) {
			foreach (JsonElement item in element.EnumerateArray()) Collect(item, found);

			return;
		}

		if (element.ValueKind != JsonValueKind.Object) return;

		if (element.TryGetProperty("uri", out JsonElement uri) && uri.GetString() is { Length: > 0 } value) {
			bool saved = element.TryGetProperty("saved", out JsonElement flag) ? flag.ValueKind == JsonValueKind.True : element.TryGetProperty("isCurated", out flag) && flag.ValueKind == JsonValueKind.True;
			found[value] = saved;
		}

		foreach (JsonProperty property in element.EnumerateObject()) Collect(property.Value, found);
	}

	private static void Playlists(JsonElement element, List<LibraryOption> playlists) {
		if (element.ValueKind == JsonValueKind.Array) {
			foreach (JsonElement item in element.EnumerateArray()) Playlists(item, playlists);

			return;
		}

		if (element.ValueKind != JsonValueKind.Object) return;

		if (element.TryGetProperty("uri", out JsonElement uri) && uri.GetString() is { } value && value.StartsWith("spotify:playlist:", StringComparison.Ordinal) && element.TryGetProperty("name", out JsonElement name) && name.GetString() is { Length: > 0 } label) playlists.Add(new LibraryOption(value, label));

		foreach (JsonProperty property in element.EnumerateObject()) Playlists(property.Value, playlists);
	}
}
