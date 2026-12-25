namespace Tempo.Core;

public static class Log
{
	private static readonly Lock Gate = new();

	public static string FilePath => Path.Combine(UserData.Directory, "tempo.log");

	private const long MaxBytes = 1024 * 1024;

	private static long _length = -1;

	public static void Write(string message) {
		string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}";

		lock (Gate) {
			try {
				if (_length < 0) {
					FileInfo file = new(FilePath);
					_length = file.Exists ? file.Length : 0;
				}

				if (_length > MaxBytes) {
					File.Move(FilePath, FilePath + ".old", overwrite: true);
					_length = 0;
				}

				File.AppendAllText(FilePath, line);
				_length += line.Length;
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			}
		}
	}
}
