using System.Text;
using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public sealed class PathfinderCatalog(ISession session, IContent content) : ICatalog, IDisposable
{
	private static bool IsPlaylist(string uri) => uri.StartsWith("spotify:playlist:", StringComparison.Ordinal);

	private async Task ChangeAsync(string[] uris, bool add, CancellationToken cancellation) {
		string[] playlists = Array.FindAll(uris, IsPlaylist);
		string[] others = Array.FindAll(uris, static uri => !IsPlaylist(uri));

		if (playlists.Length > 0) await content.ChangeRootlistAsync(playlists, add, cancellation);

		if (others.Length > 0) await (add ? LibraryActions.SaveAsync(_client, others, cancellation) : LibraryActions.RemoveAsync(_client, others, cancellation));
	}

	private readonly PathfinderClient _client = new(session);

	public async Task<TrackSummary[]> SearchTracksAsync(string query, CancellationToken cancellation) {
		string variables = $"{{\"searchTerm\":{JsonSerializer.Serialize(query, PathfinderJson.Default.String)},\"offset\":0,\"limit\":50,\"numberOfTopResults\":5,\"includeAudiobooks\":false,\"includePreReleases\":false}}";

		using JsonDocument document = await _client.QueryAsync("searchTracks", variables, cancellation);

		if (!document.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("searchV2", out JsonElement search) || search.ValueKind != JsonValueKind.Object || !search.TryGetProperty("tracksV2", out JsonElement tracks) || tracks.ValueKind != JsonValueKind.Object || !tracks.TryGetProperty("items", out JsonElement items) || items.ValueKind != JsonValueKind.Array) return [];

		List<TrackSummary> results = [];

		foreach (JsonElement entry in items.EnumerateArray()) {
			if (entry.TryGetProperty("item", out JsonElement item) && item.TryGetProperty("data", out JsonElement track) && Track(track) is { } summary) results.Add(summary);
		}

		return [.. results];
	}

	public Task<NowPlayingInfo> GetNowPlayingAsync(string trackUri, string artistUri, CancellationToken cancellation) => NowPlayingQuery.FetchAsync(_client, trackUri, artistUri, cancellation);

	public Task<Entity[]> SuggestAsync(string query, CancellationToken cancellation) => SearchQuery.SuggestAsync(_client, query, cancellation);

	public Task<SearchResults> SearchAsync(string query, CancellationToken cancellation) => SearchQuery.SearchAsync(_client, query, cancellation);

	public Task<Collection> GetCollectionAsync(string uri, int offset, int limit, CancellationToken cancellation) => CollectionQuery.FetchAsync(_client, uri, offset, limit, cancellation);

	public Task SaveAsync(string[] uris, CancellationToken cancellation) => ChangeAsync(uris, true, cancellation);

	public Task RemoveAsync(string[] uris, CancellationToken cancellation) => ChangeAsync(uris, false, cancellation);

	public async Task<bool[]> AreSavedAsync(string[] uris, CancellationToken cancellation) {
		string[] others = Array.FindAll(uris, static uri => !IsPlaylist(uri));
		bool[] saved = others.Length == 0 ? [] : await LibraryActions.AreSavedAsync(_client, others, cancellation);

		if (others.Length == uris.Length) return saved;

		HashSet<string> rootlist = [.. await content.GetRootlistAsync(cancellation)];
		bool[] result = new bool[uris.Length];
		int other = 0;

		for (int i = 0; i < uris.Length; i++) result[i] = IsPlaylist(uris[i]) ? rootlist.Contains(uris[i]) : saved[other++];

		return result;
	}

	public Task<LibraryOption[]> GetEditablePlaylistsAsync(string itemUri, CancellationToken cancellation) => LibraryActions.EditablePlaylistsAsync(_client, itemUri, cancellation);

	public Task PinAsync(string uri, bool pinned, CancellationToken cancellation) => LibraryActions.PinAsync(_client, uri, pinned, cancellation);

	public Task AddToPlaylistAsync(string playlistUri, string[] uris, CancellationToken cancellation) => LibraryActions.AddToPlaylistAsync(_client, playlistUri, uris, cancellation);

	public Task<Entity?> GetProfileAsync(CancellationToken cancellation) => ProfileQuery.FetchAsync(_client, cancellation);

	public Task<HomeSection[]> GetHomeAsync(CancellationToken cancellation) => HomeQuery.FetchAsync(_client, cancellation);

	public Task<Entity[]> GetHomeSectionAsync(string uri, CancellationToken cancellation) => HomeQuery.FetchSectionAsync(_client, uri, cancellation);

	public Task<BrowsePage> GetBrowsePageAsync(string uri, int offset, CancellationToken cancellation) => BrowseQuery.FetchAsync(_client, uri, offset, cancellation);

	public Task<Entity[]> GetBrowseSectionAsync(string uri, CancellationToken cancellation) => BrowseQuery.FetchSectionAsync(_client, uri, cancellation);

	public Task<TrackPage> GetTrackPageAsync(string uri, CancellationToken cancellation) => TrackQuery.FetchAsync(_client, uri, cancellation);

	public Task<(Entity[] Artists, Entity[] Tracks)> GetTopContentAsync(CancellationToken cancellation) => TopContentQuery.FetchAsync(_client, cancellation);

	public Task<ArtistPage> GetArtistAsync(string uri, CancellationToken cancellation) => ArtistQuery.FetchAsync(_client, uri, cancellation);

	public Task<LibraryPage> GetLibraryAsync(string[] filters, string? sortOrder, int offset, int limit, CancellationToken cancellation) => LibraryQuery.FetchAsync(_client, filters, sortOrder, offset, limit, cancellation);

	private static TrackSummary? Track(JsonElement track) {
		if (!track.TryGetProperty("uri", out JsonElement uri) || uri.GetString() is not { } trackUri) return null;

		StringBuilder artists = new();

		if (track.TryGetProperty("artists", out JsonElement list) && list.TryGetProperty("items", out JsonElement artistItems)) {
			foreach (JsonElement artist in artistItems.EnumerateArray()) {
				if (!artist.TryGetProperty("profile", out JsonElement profile) || profile.GetProperty("name").GetString() is not { } name) continue;

				if (artists.Length > 0) artists.Append(", ");

				artists.Append(name);
			}
		}

		string album = string.Empty;
		string? image = null;

		if (track.TryGetProperty("albumOfTrack", out JsonElement albumElement)) {
			album = albumElement.TryGetProperty("name", out JsonElement albumName) ? albumName.GetString() ?? string.Empty : string.Empty;
			image = SmallestImage(albumElement);
		}

		int duration = track.TryGetProperty("duration", out JsonElement durationElement) && durationElement.TryGetProperty("totalMilliseconds", out JsonElement milliseconds) ? milliseconds.GetInt32() : 0;
		string trackName = track.TryGetProperty("name", out JsonElement nameElement) ? nameElement.GetString() ?? string.Empty : string.Empty;

		return new TrackSummary(trackUri, trackName, artists.ToString(), album, TimeSpan.FromMilliseconds(duration), image);
	}

	private static string? SmallestImage(JsonElement album) {
		if (!album.TryGetProperty("coverArt", out JsonElement cover) || !cover.TryGetProperty("sources", out JsonElement sources)) return null;

		string? best = null;
		int bestWidth = int.MaxValue;

		foreach (JsonElement source in sources.EnumerateArray()) {
			int width = source.TryGetProperty("width", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : int.MaxValue - 1;

			if (width >= bestWidth) continue;

			bestWidth = width;
			best = source.GetProperty("url").GetString();
		}

		return best;
	}

	public void Dispose() => _client.Dispose();
}
