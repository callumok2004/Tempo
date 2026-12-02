namespace Tempo.Common.Spotify;

public sealed record Credit(string Name, string Role, string? Uri);

public sealed record NowPlayingInfo(string ArtistUri, string ArtistName, string? AvatarUrl, string? HeaderUrl, long MonthlyListeners, string Biography, Credit[] Credits);
