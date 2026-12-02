namespace Tempo.Core;

public static class UserData
{
	private static string? _directory;

	public static string Directory => _directory ??= Resolve();

	public static string SettingsPath => Path.Combine(Directory, "settings.json");

	public static string WindowStatePath => Path.Combine(Directory, "window.json");

	public static string GlobalStatePath => Path.Combine(Directory, "state.json");

	private static string Resolve() {
		string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

		if (roaming.Length == 0) return AppContext.BaseDirectory;

		string tempo = Path.Combine(roaming, "Tempo");

		try {
			System.IO.Directory.CreateDirectory(tempo);
			return tempo;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			return AppContext.BaseDirectory;
		}
	}
}
