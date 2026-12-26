namespace Tempo.Common.Spotify;

public sealed record EqualizerPreset(string Name, float[] Gains)
{
	public static readonly EqualizerPreset[] All = [
		new("Flat", [0f, 0f, 0f, 0f, 0f, 0f]),
		new("Acoustic", [4.9f, 3.95f, 2.15f, 1.75f, 3.5f, 2.15f]),
		new("Bass booster", [4.25f, 3.5f, 1.25f, 0f, 0f, 0f]),
		new("Bass reducer", [-4.25f, -3.5f, -1.25f, 0f, 0f, 0f]),
		new("Classical", [3.75f, 3f, -1.5f, -1.5f, 0f, 3.75f]),
		new("Dance", [6.55f, 4.99f, 1.92f, 3.65f, 5.15f, 0f]),
		new("Deep", [3.55f, 1.75f, 2.85f, 2.5f, 1.45f, -2.15f]),
		new("Electronic", [3.8f, 1.2f, -2.15f, 2.25f, 0.85f, 4.8f]),
		new("HipHop", [4.25f, 1.5f, -1f, -1f, 1.5f, 3f]),
		new("Jazz", [3f, 1.5f, -1.5f, -1.5f, 0f, 3.75f]),
		new("Latin", [3f, 0f, -1.5f, -1.5f, -1.5f, 4.5f]),
		new("Loudness", [4f, 0f, -2f, 0f, -1f, 1f]),
		new("Lounge", [-1.5f, -0.5f, 4f, 2.5f, 0f, 1f]),
		new("Piano", [2f, 0f, 3f, 1.5f, 3.5f, 3.5f]),
		new("Pop", [-1f, 0f, 4f, 4f, 2f, -1.5f]),
		new("RnB", [6.92f, 5.65f, -2.19f, -1.5f, 2.32f, 3.75f]),
		new("Rock", [4f, 3f, -0.5f, -1f, 0.5f, 4.5f]),
		new("Small speakers", [4.25f, 3.5f, 1.25f, 0f, -1.25f, -4.25f]),
		new("Spoken word", [-0.47f, 0f, 3.46f, 4.61f, 4.84f, 0f]),
		new("Treble booster", [0f, 0f, 0f, 1.25f, 2.5f, 5.5f]),
		new("Treble reducer", [0f, 0f, 0f, -1.25f, -2.5f, -5.5f]),
		new("Vocal booster", [-3f, -3f, 3.75f, 3.75f, 3f, -1.5f]),
	];

	public bool Matches(AudioSettings settings) {
		for (int i = 0; i < Gains.Length; i++)
			if (Gains[i] != settings.GetGain(i)) return false;

		return true;
	}
}
