namespace Tempo.Common.Spotify;

public sealed record AudioSettings(int Quality, bool Crossfade, int CrossfadeSeconds, bool Gapless, bool Normalize)
{
	public static readonly string[] QualityNames = ["Automatic", "Low", "Normal", "High", "Very high", "Lossless"];

	public static AudioSettings Default => new(5, false, 5, true, true);
}
