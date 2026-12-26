namespace Tempo.Common.Spotify;

public enum LoudnessLevel : byte
{
	Quiet,
	Normal,
	Loud,
}

public sealed record AccountAudio(int? Quality, bool? Gapless, bool? Crossfade, int? CrossfadeMs);

public sealed record AudioSettings(int Quality, bool Crossfade, int CrossfadeSeconds, bool Gapless, bool Normalize, LoudnessLevel Loudness = LoudnessLevel.Normal, bool Equalizer = false, float[]? Gains = null, bool AutoAdjust = true, bool Automix = true, bool Mono = false)
{
	public const int Lossless = 5;
	public const float MaxGain = 12f;

	public static readonly string[] QualityNames = ["Automatic", "Low", "Normal", "High", "Very high", "Lossless"];

	public static readonly string[] BandNames = ["60Hz", "150Hz", "400Hz", "1KHz", "2.4KHz", "15KHz"];

	public static AudioSettings Default => new(Lossless, false, 5, true, true);

	public AudioSettings With(AccountAudio account) => this with {
		Quality = account.Quality ?? Quality,
		Gapless = account.Gapless ?? Gapless,
		Crossfade = account.Crossfade ?? Crossfade,
		CrossfadeSeconds = account.CrossfadeMs is { } duration ? (int)Math.Round(duration / 1000d) : CrossfadeSeconds,
	};

	public float GetGain(int band) => Gains is { } gains && band < gains.Length ? gains[band] : 0f;

	public AudioSettings WithGain(int band, float gain) {
		float[] gains = new float[BandNames.Length];

		for (int i = 0; i < gains.Length; i++) gains[i] = i == band ? gain : GetGain(i);

		return this with { Gains = gains };
	}
}
