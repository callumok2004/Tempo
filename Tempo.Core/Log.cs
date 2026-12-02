namespace Tempo.Core;

public static class Log
{
	private static readonly Lock Gate = new();

	public static string FilePath => Path.Combine(UserData.Directory, "tempo.log");

	private const long MaxBytes = 1024 * 1024;

	private static bool _trimmed;

	public static void Write(string message) {
		string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}";

		lock (Gate) {
			try {
				if (!_trimmed) {
					_trimmed = true;
					FileInfo file = new(FilePath);

					if (file.Exists && file.Length > MaxBytes) file.Delete();
				}

				File.AppendAllText(FilePath, line);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			}
		}
	}
}
