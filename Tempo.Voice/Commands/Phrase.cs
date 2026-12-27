namespace Tempo.Voice.Commands;

internal readonly ref struct Phrase
{
	public const int MaxWords = 64;

	private readonly ReadOnlySpan<char> _text;
	private readonly ReadOnlySpan<Range> _ranges;
	private readonly ReadOnlySpan<Word> _words;

	private Phrase(ReadOnlySpan<char> text, ReadOnlySpan<Range> ranges, ReadOnlySpan<Word> words) {
		_text = text;
		_ranges = ranges;
		_words = words;

		foreach (Word word in words) {
			All |= word;

			if (word == Word.None) Unknown++;
		}
	}

	public static Phrase Read(ReadOnlySpan<char> text, Span<Range> ranges, Span<Word> words) {
		int count = text.Split(ranges, ' ', StringSplitOptions.RemoveEmptyEntries);

		for (int i = 0; i < count; i++) words[i] = Vocabulary.Find(text[ranges[i]]);

		return new Phrase(text, ranges[..count], words[..count]);
	}

	public static bool Repair(ReadOnlySpan<char> text, Span<Range> ranges, Span<Word> words, out Phrase repaired) {
		int count = text.Split(ranges, ' ', StringSplitOptions.RemoveEmptyEntries);
		bool changed = false;

		for (int i = 0; i < count; i++) {
			ReadOnlySpan<char> word = text[ranges[i]];
			words[i] = Vocabulary.Find(word);

			if (words[i] != Word.None && word is not "had" || Vocabulary.Guess(word) is var guess && guess == Word.None) continue;

			words[i] = guess;
			changed = true;
		}

		repaired = new Phrase(text, ranges[..count], words[..count]);
		return changed;
	}

	public Word All { get; }

	public int Unknown { get; }

	public int Length => _words.Length;

	public Word this[int index] => (uint)index < (uint)_words.Length ? _words[index] : Word.None;

	public ReadOnlySpan<char> At(int index) => (uint)index < (uint)_ranges.Length ? _text[_ranges[index]] : default;

	public Phrase this[Range range] => new(_text, _ranges[range], _words[range]);

	public ReadOnlySpan<char> Text => _ranges.Length == 0 ? default : _text[_ranges[0].Start.._ranges[^1].End];

	public bool Has(Word any) => (All & any) != 0;

	public bool HasText(ReadOnlySpan<char> word) {
		for (int i = 0; i < Length; i++)
			if (At(i).SequenceEqual(word)) return true;

		return false;
	}

	public bool Follows(ReadOnlySpan<char> first, ReadOnlySpan<char> second) {
		for (int i = 0; i + 1 < Length; i++)
			if (At(i).SequenceEqual(first) && At(i + 1).SequenceEqual(second)) return true;

		return false;
	}

	public int IndexOf(Word any, int start = 0) {
		for (int i = start; i < _words.Length; i++)
			if ((_words[i] & any) != 0) return i;

		return -1;
	}

	public int LastIndexOf(Word any) {
		for (int i = _words.Length - 1; i >= 0; i--)
			if ((_words[i] & any) != 0) return i;

		return -1;
	}

	public Phrase TrimStart(Word any) {
		int start = 0;

		while (start < Length && (_words[start] & any) != 0) start++;

		return this[start..];
	}

	public Phrase TrimEnd(Word any) {
		int end = Length;

		while (end > 0 && (_words[end - 1] & any) != 0) end--;

		return this[..end];
	}

	public bool Only(Word allowed) {
		foreach (Word word in _words)
			if ((word & allowed) == 0) return false;

		return true;
	}

	public int? ReadNumber() {
		int first = -1;

		for (int i = 0; i < Length && first < 0; i++)
			if ((_words[i] & Word.Number) != 0 && !(At(i).SequenceEqual("one") && (this[i - 1] & (Word.This | Word.Next | Word.Previous | Word.Last | Word.Different)) != 0)) first = i;

		if (first < 0) return null;

		int total = 0;

		for (int i = first; i < Length && (_words[i] & Word.Number) != 0; i++) {
			int value = Vocabulary.Value(At(i));
			total = value == 100 ? Math.Max(1, total) * 100 : total + value;
		}

		return total;
	}
}
