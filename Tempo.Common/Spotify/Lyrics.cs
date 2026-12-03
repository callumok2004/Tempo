namespace Tempo.Common.Spotify;

public sealed record LyricLine(TimeSpan Start, string Words);

public sealed record Lyrics(bool Synced, LyricLine[] Lines, string Provider);
