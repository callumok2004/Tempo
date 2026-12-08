namespace Tempo.Common.Spotify;

public sealed record ArtistTrack(Entity Track, long PlayCount, bool Explicit);

public sealed record ArtistPage(string Uri, string Name, bool Verified, long MonthlyListeners, long Followers, string? HeaderUrl, string? AvatarUrl, string? Biography, ArtistTrack[] TopTracks, Entity[] Releases, Entity[] Albums, Entity[] Singles, Entity[] Compilations,Entity[] RelatedArtists, Entity[] AppearsOn, Entity[] DiscoveredOn);
