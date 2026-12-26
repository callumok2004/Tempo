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

	public void Dispose() => _client.Dispose();
}
