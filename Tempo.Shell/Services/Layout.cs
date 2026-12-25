using System.Text.Json;

using Tempo.Core;

namespace Tempo.Shell.Services;

public static class Layout
{
	private static Dictionary<string, string>? _values;

	private static string FilePath => Path.Combine(UserData.Directory, "state.json");

	private static string LegacyPath => Path.Combine(UserData.Directory, "layout.json");

	public static float Get(string key, float fallback) => Values.TryGetValue(key, out string? value) && float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsed) ? parsed : fallback;

	public static string? GetText(string key) => Values.TryGetValue(key, out string? value) ? value : null;

	public static string[] GetList(string key) => GetText(key) is { Length: > 0 } value ? value.Split('\n') : [];

	public static void Set(string key, float value) => SetText(key, value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));

	public static void SetList(string key, IEnumerable<string> values) => SetText(key, string.Join('\n', values));

	public static void SetText(string key, string? value) {
		if (GetText(key) == value) return;

		if (value is null) Values.Remove(key);
		else Values[key] = value;

		try {
			File.WriteAllText(FilePath, JsonSerializer.Serialize(Values, ShellJson.Default.DictionaryStringString));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
		}
	}

	private static Dictionary<string, string> Values => _values ??= Load();

	private static Dictionary<string, string> Load() {
		try {
			if (File.Exists(FilePath) && JsonSerializer.Deserialize(File.ReadAllText(FilePath), ShellJson.Default.DictionaryStringString) is { } loaded) return loaded;

			if (File.Exists(LegacyPath) && JsonSerializer.Deserialize(File.ReadAllText(LegacyPath), ShellJson.Default.DictionaryStringSingle) is { } legacy) return legacy.ToDictionary(pair => pair.Key, pair => pair.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) {
		}

		return [];
	}
}
