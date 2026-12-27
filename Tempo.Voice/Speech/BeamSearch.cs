using System.Numerics.Tensors;

namespace Tempo.Voice.Speech;

internal sealed class BeamSearch
{
	public const int Width = 8;

	private const int Blank = 0;
	private const int LongestHistory = 2048;

	private readonly Lexicon _lexicon;
	private readonly float[] _odds;
	private readonly float[] _bonuses;
	private readonly (int Parent, int Token)[] _history = new (int, int)[LongestHistory];
	private readonly Path[] _paths = new Path[Width];
	private readonly Path[] _found = new Path[Width * 2];
	private readonly char[] _text = new char[1024];
	private int _length;
	private int _written;

	private struct Path
	{
		public float Score;
		public float Bonus;
		public int Node;
		public int Entry;
		public int Token;

		public readonly float Total => Score + Bonus;
	}

	public BeamSearch(Lexicon lexicon) {
		_lexicon = lexicon;
		_odds = new float[lexicon.Count];
		_bonuses = new float[lexicon.Count];
		Reset();
	}

	public int Count { get; private set; }

	public ReadOnlySpan<char> Text => _text.AsSpan(0, _length);

	public (int Before, int Last) GetContext(int index) {
		(int parent, int token) = _history[_paths[index].Entry];
		return parent < 0 ? (-1, Blank) : (Math.Max(Blank, _history[parent].Token), token);
	}

	public void Reset() {
		_history[0] = (-1, Blank);
		_written = 1;
		_paths[0] = default;
		Count = 1;
		_length = 0;
	}

	public void Advance(ReadOnlySpan<float> scores) {
		int count = Count;
		int found = count;
		Span<Path> next = _found;

		for (int i = 0; i < count; i++) {
			next[i] = _paths[i];
			next[i].Token = Blank;
			next[i].Score = float.NegativeInfinity;
		}

		for (int i = 0; i < count; i++) {
			ref readonly Path path = ref _paths[i];
			ReadOnlySpan<float> row = scores.Slice(i * _odds.Length, _odds.Length);
			float highest = TensorPrimitives.Max(row);
			TensorPrimitives.Subtract(row, highest, _odds);
			TensorPrimitives.Exp(_odds, _odds);
			float total = highest + MathF.Log(TensorPrimitives.Sum(_odds));
			next[i].Score = Join(next[i].Score, path.Score + row[Blank] - total);
			_lexicon.Score(path.Node, _bonuses);
			float offset = path.Score - total;

			for (int j = 0; j < count; j++) {
				(int parent, int token) = _history[_paths[j].Entry];

				if (parent != path.Entry) continue;

				next[j].Score = Join(next[j].Score, offset + row[token]);
				_bonuses[token] = float.NegativeInfinity;
			}

			TensorPrimitives.Add(row, _bonuses, _odds);
			_odds[Blank] = float.NegativeInfinity;

			for (int picked = 0; picked < Width; picked++) {
				int token = TensorPrimitives.IndexOfMax(_odds);
				Path candidate = new() { Score = offset + row[token], Bonus = path.Bonus + _bonuses[token], Node = path.Node, Entry = path.Entry, Token = token };

				if (float.IsNegativeInfinity(_odds[token]) || !Insert(candidate, count, ref found)) break;

				_odds[token] = float.NegativeInfinity;
			}
		}

		Keep(next[..found]);
	}

	private bool Insert(Path candidate, int first, ref int found) {
		int at = found;

		while (at > first && _found[at - 1].Total < candidate.Total) at--;

		if (at >= first + Width) return false;

		found = Math.Min(found + 1, first + Width);
		_found.AsSpan(at, found - at - 1).CopyTo(_found.AsSpan(at + 1));
		_found[at] = candidate;
		return true;
	}

	private void Keep(Span<Path> found) {
		found.Sort(static (a, b) => b.Total.CompareTo(a.Total));
		Count = Math.Min(Width, found.Length);
		float best = found[0].Score;

		for (int i = 0; i < Count; i++) {
			Path path = found[i];
			path.Score -= best;

			if (path.Token != Blank) {
				path.Node = _lexicon.Next(path.Node, path.Token);
				path.Entry = Record(path.Entry, path.Token);
			}

			_paths[i] = path;
		}
	}

	private int Record(int parent, int token) {
		for (int i = _written - 1; i > parent; i--)
			if (_history[i] == (parent, token)) return i;

		if (_written == LongestHistory) return parent;

		_history[_written] = (parent, token);
		return _written++;
	}

	private static float Join(float a, float b) {
		float high = MathF.Max(a, b);
		return float.IsNegativeInfinity(high) ? high : high + MathF.Log(1f + MathF.Exp(MathF.Min(a, b) - high));
	}

	public bool Read() {
		int best = 0;

		for (int i = 1; i < Count; i++)
			if (_paths[i].Total - _lexicon.Owed(_paths[i].Node) > _paths[best].Total - _lexicon.Owed(_paths[best].Node)) best = i;

		Span<char> text = stackalloc char[_text.Length];
		int start = text.Length;

		for (int entry = _paths[best].Entry; entry > 0; entry = _history[entry].Parent) {
			ReadOnlySpan<char> piece = _lexicon[_history[entry].Token];

			for (int i = piece.Length - 1; i >= 0 && start > 0; i--)
				if (piece[i] == Lexicon.Boundary || char.IsAsciiLetterOrDigit(piece[i])) text[--start] = piece[i] == Lexicon.Boundary ? ' ' : char.ToLowerInvariant(piece[i]);
		}

		if (start < text.Length && text[start] == ' ') start++;

		ReadOnlySpan<char> read = text[start..];

		if (read.SequenceEqual(Text)) return false;

		read.CopyTo(_text);
		_length = read.Length;
		return true;
	}
}
