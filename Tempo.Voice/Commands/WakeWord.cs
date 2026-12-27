using Tempo.Core;

namespace Tempo.Voice.Commands;

internal static class WakeWord
{
	private const string Name = "spotify";
	private const int Longest = 12;

	private static readonly string[] Lookalikes = ["shopify", "specify", "specified", "notify", "notified", "modify", "modified", "testify", "certify", "fortify", "justify", "satisfy", "satisfied", "spotted", "spotless", "sporty", "spots", "party", "parties", "sparkly", "sparta", "sparked", "spooky"];

	public static bool Find(ReadOnlySpan<char> text, out int start, out int end) {
		start = 0;
		end = 0;
		int previous = -1;
		bool found = false;

		for (int at = 0; at < text.Length;) {
			int space = text[at..].IndexOf(' ');
			int stop = space < 0 ? text.Length : at + space;

			if (Matches(text[at..stop])) (start, end, found) = (at, stop, true);
			else if (previous >= 0 && text[previous..at] is "spot " or "spots " or "spy " or "spar " && Matches(text[previous..stop])) (start, end, found) = (previous, stop, true);

			previous = at;
			at = stop + 1;
		}

		return found;
	}

	public static bool IsCall(ReadOnlySpan<char> before) {
		Phrase phrase = Phrase.Read(before, stackalloc Range[Phrase.MaxWords], stackalloc Word[Phrase.MaxWords]);
		return phrase.Only(Word.Filler | Word.Polite) || phrase.Length == 1 && phrase.Unknown == 1;
	}

	private static bool Matches(ReadOnlySpan<char> word) {
		if (word.Length is < 5 or > Longest) return false;

		foreach (string other in Lookalikes)
			if (word.SequenceEqual(other)) return false;

		Span<char> plain = stackalloc char[Longest];
		int length = 0;

		foreach (char letter in word)
			if (letter != ' ') plain[length++] = letter;

		length = Collapse(plain, length, "ough", 'o');
		length = Collapse(plain, length, "ph", 'f');
		ReadOnlySpan<char> sound = plain[..length];

		if (sound.EndsWith("ied")) {
			plain[length - 3] = 'y';
			sound = plain[..(length - 2)];
		}

		if (sound.EndsWith("ying")) sound = sound[..^3];

		if (sound.EndsWith("potify") || sound.EndsWith("podify") || sound.EndsWith("botify") || sound.EndsWith("bodify")) return true;

		if (sound is "sparti" or "sparty" or "spodi" or "spoti" or "spotty" or "spottie") return true;

		if (!sound.EndsWith("fy") && !sound.EndsWith("fi")) return false;

		return Similarity.Distance(sound, Name) <= (sound[0] == 's' ? 3 : 2);
	}

	private static int Collapse(Span<char> text, int length, ReadOnlySpan<char> spelling, char sound) {
		int at = text[..length].IndexOf(spelling);

		if (at < 0) return length;

		text[at] = sound;
		text[(at + spelling.Length)..length].CopyTo(text[(at + 1)..]);
		return length - spelling.Length + 1;
	}
}
