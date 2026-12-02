using System.Text.Json;

using Tempo.Core;

namespace Tempo.Shell;

public static class Layout
{
	private static Dictionary<string, float>? _values;

	private static string FilePath => Path.Combine(UserData.Directory, "layout.json");

	public static float Get(string key, float fallback) => Values.TryGetValue(key, out float value) ? value : fallback;

	public static void Set(string key, float value) {
		Values[key] = value;

		try {
			File.WriteAllText(FilePath, JsonSerializer.Serialize(Values, ShellJson.Default.DictionaryStringSingle));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
		}
	}

	private static Dictionary<string, float> Values => _values ??= Load();

	private static Dictionary<string, float> Load() {
		try {
			if (File.Exists(FilePath) && JsonSerializer.Deserialize(File.ReadAllText(FilePath), ShellJson.Default.DictionaryStringSingle) is { } loaded) return loaded;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) {
		}

		return [];
	}
}
