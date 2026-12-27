using System.Runtime.InteropServices;

namespace Tempo.Voice.Speech;

internal sealed class Lexicon
{
	public const int None = -1;
	public const int Start = 1;
	public const char Boundary = '▁';

	private const int Anywhere = 0;
	private const int LongestWord = 48;
	private const float WakeBoost = 8f;
	private const float OpenerBoost = 4f;
	private const float WordBoost = 2f;

	public const string WakeWord = "spotify";
	private const string Leads = "hey yo okay please just can you could now and";
	private const string Openers = "play skip next pause stop resume mute unmute louder quieter turn volume raise lower increase decrease shuffle repeat loop like love save add remove queue what who whats whos go back previous restart open show search find put set follow start continue clear keep cancel";
	private const string Words = "play played song songs track music next skip previous last back go pause stop resume continue keep playing start again restart like liked love save favourites add remove this my to the queue playlist album artist volume up down turn it louder quieter mute unmute shuffle repeat loop off on what who is lyrics show open search for find dj put some set percent seconds second minutes minute forward rewind ten twenty thirty forty fifty sixty seventy eighty ninety hundred home settings follow cancel never mind clear called";

	private readonly string[] _pieces;
	private readonly bool[] _starts;
	private readonly Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> _ids;
	private readonly List<Node> _nodes = [new Node(None) { Ends = true }, new Node(None) { Ends = true, Next = Start }];

	private struct Node(int token)
	{
		public readonly int Token = token;
		public float Score;
		public int Next;
		public int Child = None;
		public int Sibling = None;
		public bool Ends;
	}

	public Lexicon(string path) {
		Dictionary<string, int> ids = new(1100);

		foreach (string line in File.ReadLines(path)) ids[line[..line.LastIndexOf(' ')]] = ids.Count;

		_pieces = [.. ids.Keys];
		_starts = Array.ConvertAll(_pieces, static piece => piece[0] == Boundary || !char.IsAsciiLetter(piece[0]));
		_ids = ids.GetAlternateLookup<ReadOnlySpan<char>>();

		foreach (int root in (ReadOnlySpan<int>)[Anywhere, Start]) {
			AddAll(root, Words, WordBoost, Anywhere);
			AddAll(root, Leads, WordBoost, Start);
			AddAll(root, WakeWord, WakeBoost, Start);
		}

		AddAll(Start, Openers, OpenerBoost, Anywhere);
	}

	public int Count => _pieces.Length;

	public int Blank => _pieces.Length - 1;

	public ReadOnlySpan<char> this[int token] => _pieces[token];

	public bool IsMark(int token) => _pieces[token] is [not Boundary, ..] && !char.IsAsciiLetter(_pieces[token][0]);

	private void AddAll(int root, ReadOnlySpan<char> words, float boost, int next) {
		Span<int> tokens = stackalloc int[LongestWord];

		foreach (Range range in words.Split(' ')) {
			Add(root, Split(words[range], false, tokens), boost, next);
			Add(root, Split(words[range], true, tokens), boost, next);
		}
	}

	public ReadOnlySpan<int> Split(ReadOnlySpan<char> phrase, bool capital, Span<int> tokens) {
		Span<char> text = stackalloc char[LongestWord];
		int length = 0;
		int count = 0;

		foreach (Range range in phrase.Split(' ')) {
			text[0] = Boundary;
			phrase[range].CopyTo(text[1..]);
			length = phrase[range].Length + 1;

			if (capital && count == 0) text[1] = char.ToUpperInvariant(text[1]);

			count += Merge(text[..length], tokens[count..]);
		}

		return tokens[..count];
	}

	private int Merge(ReadOnlySpan<char> word, Span<int> tokens) {
		Span<int> ends = stackalloc int[LongestWord];
		int count = word.Length;

		for (int i = 0; i < count; i++) ends[i] = i + 1;

		while (true) {
			int best = int.MaxValue;
			int at = 0;

			for (int i = 0; i < count - 1; i++)
				if (_ids.TryGetValue(word[(i == 0 ? 0 : ends[i - 1])..ends[i + 1]], out int id) && id < best) (best, at) = (id, i);

			if (best == int.MaxValue) break;

			ends[(at + 1)..count].CopyTo(ends[at..]);
			count--;
		}

		for (int i = 0; i < count; i++) tokens[i] = _ids[word[(i == 0 ? 0 : ends[i - 1])..ends[i]]];

		return count;
	}

	private void Add(int root, ReadOnlySpan<int> tokens, float boost, int next) {
		int node = root;

		for (int i = 0; i < tokens.Length; i++) {
			node = Extend(node, tokens[i]);
			ref Node reached = ref CollectionsMarshal.AsSpan(_nodes)[node];
			reached.Score = MathF.Max(reached.Score, boost * (i + 1) / tokens.Length);

			if (i < tokens.Length - 1) continue;

			reached.Ends = true;
			reached.Next = Math.Max(reached.Next, next);
		}
	}

	private int Extend(int node, int token) {
		int next = Follow(node, token);

		if (next != None) return next;

		_nodes.Add(new Node(token) { Sibling = _nodes[node].Child });
		CollectionsMarshal.AsSpan(_nodes)[node].Child = _nodes.Count - 1;
		return _nodes.Count - 1;
	}

	private int Follow(int node, int token) {
		for (int child = _nodes[node].Child; child != None; child = _nodes[child].Sibling)
			if (_nodes[child].Token == token) return child;

		return None;
	}

	private int RootAfter(int node) => node != None && _nodes[node].Ends ? _nodes[node].Next : Anywhere;

	public float Owed(int node) => node == None || _nodes[node].Ends ? 0f : _nodes[node].Score;

	public int Next(int node, int token) => _starts[token] ? IsMark(token) ? RootAfter(node) : Follow(RootAfter(node), token) : node == None ? None : Follow(node, token);

	public void Score(int node, Span<float> bonuses) {
		float started = -Owed(node);
		float continued = node == None ? 0f : -_nodes[node].Score;

		for (int token = 0; token < bonuses.Length; token++) bonuses[token] = _starts[token] ? started : continued;

		Encourage(RootAfter(node), bonuses);

		if (node > Start) Encourage(node, bonuses);
	}

	private void Encourage(int node, Span<float> bonuses) {
		for (int child = _nodes[node].Child; child != None; child = _nodes[child].Sibling) bonuses[_nodes[child].Token] += _nodes[child].Score;
	}
}
