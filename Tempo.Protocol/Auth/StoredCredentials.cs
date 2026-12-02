using System.Text;

using Tempo.Core;
using Tempo.Core.Native;

namespace Tempo.Protocol.Auth;

public static class StoredCredentials
{
	private static string FilePath => Path.Combine(UserData.Directory, "credentials.bin");

	public static string? LoadRefreshToken() {
		try {
			if (!File.Exists(FilePath) || DataProtection.Unprotect(File.ReadAllBytes(FilePath)) is not { } plain) return null;

			return Encoding.UTF8.GetString(plain);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException) {
			return null;
		}
	}

	public static void SaveRefreshToken(string refreshToken) {
		if (DataProtection.Protect(Encoding.UTF8.GetBytes(refreshToken)) is not { } sealedData) return;

		try {
			File.WriteAllBytes(FilePath, sealedData);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
		}
	}

	public static void Clear() {
		try {
			File.Delete(FilePath);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
		}
	}
}
