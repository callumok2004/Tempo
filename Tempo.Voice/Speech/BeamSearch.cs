using System.Numerics.Tensors;

namespace Tempo.Voice.Speech;

internal sealed class BeamSearch
{
	private const int Width = 8;
	private const int LongestHistory = 4096;
	private const int LongestText = 1024;
	private const float Never = float.NegativeInfinity;

	private readonly Lexicon _lexicon;
	private readonly int _blank;
	private readonly float[] _odds;
	private readonly float[] _bonuses;
	private readonly (int Parent, int Token, int Step)[] _history = new (int, int, int)[LongestHistory];
	private readonly Path[] _paths = new Path[Width];
	private readonly Path[] _found = new Path[Width * 2];
	private readonly char[] _text = new char[LongestText];
	private readonly byte[] _steps = new byte[LongestText];
	private int _count;
	private int _written;
	private int _start = LongestText;

	private struct Path
	{
		public float Rested;
		public float Spoken;
		public float Bonus;
		public int Node;
		public int Entry;
		public int Added;

		public readonly float Score => Join(Rested, Spoken);

		public readonly float Total => Score + Bonus;
	}

	public BeamSearch(Lexicon lexicon) {
		_lexicon = lexicon;
		_blank = lexicon.Blank;
		_odds = new float[lexicon.Count];
		_bonuses = new float[lexicon.Count];
	}

	public ReadOnlySpan<char> Text => _text.AsSpan(_start);

	public int StepOf(int letter) => _steps[_start + letter];

	public void Read(ReadOnlySpan<float> scores) {
		_history[0] = (Lexicon.None, _blank, 0);
		_written = 1;
		_paths[0] = new Path { Spoken = Never, Node = Lexicon.Start };
		_count = 1;

		for (int step = 0; step * _odds.Length < scores.Length; step++) Advance(scores.Slice(step * _odds.Length, _odds.Length), step);

		Write();
	}

	private void Advance(ReadOnlySpan<float> row, int step) {
		int count = _count;
		int found = count;
		Span<Path> next = _found;

		for (int i = 0; i < count; i++) {
			next[i] = _paths[i];
			next[i].Added = _blank;
			next[i].Rested = _paths[i].Score + row[_blank];
			next[i].Spoken = _paths[i].Entry == 0 ? Never : _paths[i].Spoken + row[_history[_paths[i].Entry].Token];
		}

		for (int i = 0; i < count; i++) {
			ref readonly Path path = ref _paths[i];
			int last = _history[path.Entry].Token;
			float score = path.Score;
			_lexicon.Score(path.Node, _bonuses);

			for (int j = 0; j < count; j++) {
				(int parent, int token, _) = _history[_paths[j].Entry];

				if (parent != path.Entry) continue;

				next[j].Spoken = Join(next[j].Spoken, (token == last ? path.Rested : score) + row[token]);
				_bonuses[token] = Never;
			}

			TensorPrimitives.Add(row, _bonuses, _odds);
			_odds[_blank] = Never;

			if (last != _blank) _odds[last] += path.Rested - score;

			for (int picked = 0; picked < Width; picked++) {
				int token = TensorPrimitives.IndexOfMax(_odds);
				Path candidate = new() { Rested = Never, Spoken = (token == last ? path.Rested : score) + row[token], Bonus = path.Bonus + _bonuses[token], Node = path.Node, Entry = path.Entry, Added = token };

				if (float.IsNegativeInfinity(_odds[token]) || !Insert(candidate, count, ref found)) break;

				_odds[token] = Never;
			}
		}

		Keep(next[..found], step);
	}

	private bool Insert(in Path candidate, int first, ref int found) {
		int at = found;

		while (at > first && _found[at - 1].Total < candidate.Total) at--;

		if (at >= first + Width) return false;

		found = Math.Min(found + 1, first + Width);
		_found.AsSpan(at, found - at - 1).CopyTo(_found.AsSpan(at + 1));
		_found[at] = candidate;
		return true;
	}

	private void Keep(Span<Path> found, int step) {
		found.Sort(static (a, b) => b.Total.CompareTo(a.Total));
		_count = Math.Min(Width, found.Length);
		float best = found[0].Score;

		for (int i = 0; i < _count; i++) {
			Path path = found[i];
			path.Rested -= best;
			path.Spoken -= best;

			if (path.Added != _blank) {
				path.Node = _lexicon.Next(path.Node, path.Added);
				path.Entry = Record(path.Entry, path.Added, step);
			}

			_paths[i] = path;
		}
	}

	private int Record(int parent, int token, int step) {
		for (int i = _written - 1; i > parent; i--)
			if (_history[i].Parent == parent && _history[i].Token == token) return i;

		if (_written == LongestHistory) return parent;

		_history[_written] = (parent, token, step);
		return _written++;
	}

	private static float Join(float a, float b) {
		float high = MathF.Max(a, b);
		return float.IsNegativeInfinity(high) ? high : high + MathF.Log(1f + MathF.Exp(MathF.Min(a, b) - high));
	}

	private void Write() {
		int best = 0;

		for (int i = 1; i < _count; i++)
			if (_paths[i].Total - _lexicon.Owed(_paths[i].Node) > _paths[best].Total - _lexicon.Owed(_paths[best].Node)) best = i;

		_start = LongestText;

		for (int entry = _paths[best].Entry; entry > 0; entry = _history[entry].Parent) {
			ReadOnlySpan<char> piece = _lexicon[_history[entry].Token];

			for (int i = piece.Length - 1; i >= 0 && _start > 0; i--) {
				if (piece[i] != Lexicon.Boundary && !char.IsAsciiLetterOrDigit(piece[i])) continue;

				_text[--_start] = piece[i] == Lexicon.Boundary ? ' ' : char.ToLowerInvariant(piece[i]);
				_steps[_start] = (byte)_history[entry].Step;
			}
		}

		if (_start < LongestText && _text[_start] == ' ') _start++;
	}
}
