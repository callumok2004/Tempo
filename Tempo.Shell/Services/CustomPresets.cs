using System.Text.Json.Nodes;

using Tempo.Common.Spotify;
using Tempo.Core;

namespace Tempo.Shell.Services;

public static class CustomPresets
{
	private const string Key = "equalizer.presets";

	public static EqualizerPreset[] All { get; private set; } = Load();

	public static bool Exists(string name) => Array.Exists(All, preset => preset.Name == name) || Array.Exists(EqualizerPreset.All, preset => preset.Name == name);

	public static void Save(string name, AudioSettings audio) => Store([.. All, new EqualizerPreset(name, [.. AudioSettings.BandNames.Select((_, band) => audio.GetGain(band))])]);

	public static void Delete(string name) => Store(Array.FindAll(All, preset => preset.Name != name));

	private static void Store(EqualizerPreset[] presets) {
		All = presets;
		JsonNode?[] items = Array.ConvertAll(presets, static JsonNode? (EqualizerPreset preset) => new JsonObject { ["name"] = preset.Name, ["gains"] = new JsonArray(Array.ConvertAll(preset.Gains, static JsonNode? (float gain) => (double)gain)) });
		Settings.Current.SetValue(Key, items.Length == 0 ? null : new JsonArray(items));
	}

	private static EqualizerPreset[] Load() {
		if (Settings.Current.GetRaw(Key) is not JsonArray saved) return [];

		List<EqualizerPreset> presets = [];

		foreach (JsonNode? item in saved) {
			if (item is not JsonObject entry || entry["name"] is not JsonValue label || !label.TryGetValue(out string? name) || entry["gains"] is not JsonArray gains || gains.Count != AudioSettings.BandNames.Length) continue;

			presets.Add(new EqualizerPreset(name, [.. gains.Select(static gain => gain is JsonValue value && value.TryGetValue(out double number) ? (float)Math.Clamp(number, -AudioSettings.MaxGain, AudioSettings.MaxGain) : 0f)]));
		}

		return [.. presets];
	}
}
