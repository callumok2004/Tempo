namespace Tempo.Common.Spotify;

public sealed record TrackSummary(string Uri, string Name, string Artists, string Album, TimeSpan Duration, string? ImageUrl);

public interface ICatalog
{
	Task<TrackSummary[]> SearchTracksAsync(string query, CancellationToken cancellation);
	Task<NowPlayingInfo> GetNowPlayingAsync(string trackUri, string artistUri, CancellationToken cancellation);
	Task<Entity[]> SuggestAsync(string query, CancellationToken cancellation);
	Task<SearchResults> SearchAsync(string query, CancellationToken cancellation);
	Task<Collection> GetCollectionAsync(string uri, int offset, int limit, CancellationToken cancellation);
	Task SaveAsync(string[] uris, CancellationToken cancellation);
	Task RemoveAsync(string[] uris, CancellationToken cancellation);
	Task<bool[]> AreSavedAsync(string[] uris, CancellationToken cancellation);
	Task<LibraryOption[]> GetEditablePlaylistsAsync(string itemUri, CancellationToken cancellation);
	Task PinAsync(string uri, bool pinned, CancellationToken cancellation);
	Task AddToPlaylistAsync(string playlistUri, string[] uris, CancellationToken cancellation);
	Task<Entity?> GetProfileAsync(CancellationToken cancellation);
	Task<HomeSection[]> GetHomeAsync(CancellationToken cancellation);
	Task<Entity[]> GetHomeSectionAsync(string uri, CancellationToken cancellation);
	Task<BrowsePage> GetBrowsePageAsync(string uri, int offset, CancellationToken cancellation);
	Task<Entity[]> GetBrowseSectionAsync(string uri, CancellationToken cancellation);
	Task<TrackPage> GetTrackPageAsync(string uri, CancellationToken cancellation);
	Task<(Entity[] Artists, Entity[] Tracks)> GetTopContentAsync(CancellationToken cancellation);
	Task<ArtistPage> GetArtistAsync(string uri, CancellationToken cancellation);
	Task<LibraryPage> GetLibraryAsync(string[] filters, string? sortOrder, int offset, int limit, CancellationToken cancellation);
}
