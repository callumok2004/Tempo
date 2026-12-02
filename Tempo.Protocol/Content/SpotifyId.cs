using System.Numerics;

namespace Tempo.Protocol.Content;

public static class SpotifyId
{
	private const string Alphabet = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

	public static byte[] ToGid(ReadOnlySpan<char> uri) {
		int colon = uri.LastIndexOf(':');
		ReadOnlySpan<char> id = colon >= 0 ? uri[(colon + 1)..] : uri;

		BigInteger value = BigInteger.Zero;

		foreach (char character in id) {
			int digit = Alphabet.IndexOf(character);

			if (digit < 0) throw new FormatException($"Invalid Spotify id '{id}'.");

			value = (value * 62) + digit;
		}

		byte[] bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
		byte[] gid = new byte[16];
		bytes.CopyTo(gid, 16 - bytes.Length);
		return gid;
	}

	public static string ToBase62(ReadOnlySpan<byte> gid) {
		BigInteger value = new(gid, isUnsigned: true, isBigEndian: true);
		Span<char> buffer = stackalloc char[22];

		for (int i = buffer.Length - 1; i >= 0; i--) {
			value = BigInteger.DivRem(value, 62, out BigInteger remainder);
			buffer[i] = Alphabet[(int)remainder];
		}

		return new string(buffer);
	}
}
