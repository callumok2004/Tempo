using System.Runtime.InteropServices;

namespace Tempo.Core.Native;

public static unsafe partial class DataProtection
{
	private const string Crypt32 = "crypt32.dll";
	private const uint UiForbidden = 0x1;

	[StructLayout(LayoutKind.Sequential)]
	private struct Blob
	{
		public int Size;
		public byte* Data;
	}

	[LibraryImport(Crypt32, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static partial bool CryptProtectData(Blob* input, char* description, Blob* entropy, nint reserved, nint prompt, uint flags, Blob* output);

	[LibraryImport(Crypt32, SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static partial bool CryptUnprotectData(Blob* input, char** description, Blob* entropy, nint reserved, nint prompt, uint flags, Blob* output);

	[LibraryImport(Win32.Kernel32)]
	private static partial nint LocalFree(nint memory);

	public static byte[]? Protect(ReadOnlySpan<byte> data) {
		fixed (byte* pointer = data) {
			Blob input = new() { Size = data.Length, Data = pointer };
			Blob output = default;

			if (!CryptProtectData(&input, null, null, 0, 0, UiForbidden, &output)) return null;

			return Take(output);
		}
	}

	public static byte[]? Unprotect(ReadOnlySpan<byte> data) {
		fixed (byte* pointer = data) {
			Blob input = new() { Size = data.Length, Data = pointer };
			Blob output = default;

			if (!CryptUnprotectData(&input, null, null, 0, 0, UiForbidden, &output)) return null;

			return Take(output);
		}
	}

	private static byte[] Take(Blob blob) {
		byte[] result = new ReadOnlySpan<byte>(blob.Data, blob.Size).ToArray();
		LocalFree((nint)blob.Data);
		return result;
	}
}
