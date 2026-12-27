namespace Tempo.Core;

public static class Similarity
{
	private const int Longest = 64;

	public static float Of(ReadOnlySpan<char> left, ReadOnlySpan<char> right) {
		Span<char> first = stackalloc char[Longest];
		Span<char> second = stackalloc char[Longest];
		first = first[..Plain(left, first)];
		second = second[..Plain(right, second)];
		int longest = Math.Max(first.Length, second.Length);
		return longest == 0 ? 0f : 1f - (Distance(first, second) / (float)longest);
	}

	private static int Plain(ReadOnlySpan<char> text, Span<char> plain) {
		int length = 0;

		foreach (char character in text)
			if (length < plain.Length && char.IsLetterOrDigit(character)) plain[length++] = char.ToLowerInvariant(character);

		return length;
	}

	public static int Distance(ReadOnlySpan<char> left, ReadOnlySpan<char> right) {
		Span<int> row = stackalloc int[right.Length + 1];

		for (int i = 0; i < row.Length; i++) row[i] = i;

		for (int i = 0; i < left.Length; i++) {
			int diagonal = row[0];
			row[0] = i + 1;

			for (int j = 0; j < right.Length; j++) {
				int above = row[j + 1];
				row[j + 1] = Math.Min(Math.Min(above, row[j]) + 1, diagonal + (left[i] == right[j] ? 0 : 1));
				diagonal = above;
			}
		}

		return row[^1];
	}
}
