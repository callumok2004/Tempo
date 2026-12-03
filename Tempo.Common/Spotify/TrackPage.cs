namespace Tempo.Common.Spotify;

public sealed record TrackPage(Entity Track, string? CoverUrl, string Year, long PlayCount, bool Explicit, string? AlbumName, string? ArtistImageUrl);
