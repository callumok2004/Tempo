using System.Runtime.InteropServices;

namespace Tempo.Voice.Speech;

internal sealed class Lexicon
{
	public const int None = -1;

	private const float WakeBoost = 4f;
	private const float SoundalikeBoost = 3.5f;
	private const float WordBoost = 1.5f;
	public const char Boundary = '▁';

	private static readonly (float Boost, string Words)[] Known = [
		(WakeBoost, "SP-O-T-IF-Y"),
		(SoundalikeBoost, "BO-T-IF-Y PO-T-IF-Y SP-O-D-IF-Y BO-D-IF-Y PO-D-IF-Y"),
		(WordBoost, "HE-Y PLAY PLAY-ED SO-NG SO-NG-S TRA-CK MU-S-IC NEXT S-K-I-P PRE-V-IOUS LAST BACK GO PA-U-SE ST-O-P RE-S-U-ME CON-T-IN-U-E KEEP PLAY-ING START AGAIN RE-S-T-AR-T LIKE LIKE-D LOVE SA-VE FA-VO-UR-IT-ES A-D-D RE-MO-VE THIS MY TO THE QU-E-U-E PLAY-L-IST A-L-B-UM A-R-T-IST -VO-LU-ME UP DOWN TURN IT LO-U-DER QU-I-E-TER MU-TE UN-M-U-TE S-H-U-FF-LE RE-PE-AT LO-O-P OF-F ON WHAT WHO IS -LY-RI-C-S SHOW O-P-EN SE-AR-CH FOR FIND -D-J PUT SOME SE-T PER-C-ENT SECOND-S SECOND MIN-U-TE-S MIN-U-TE FOR-WARD RE-W-IN-D T-EN TWENTY TH-IR-TY FOR-TY FI-F-TY SIX-TY SE-VE-N-TY E-IGHT-Y NINE-TY HUNDRED HOME SE-T-T-ING-S F-O-LL-OW CAN-CE-L NEVER MIN-D C-LE-AR WHAT-S CALL-ED P-LE-AS-E"),
	];

	private readonly string[] _pieces;
	private readonly bool[] _starts;
	private readonly Dictionary<string, int> _ids = [];
	private readonly List<Node> _nodes = [new Node(None, 0f)];

	private struct Node(int token, float score)
	{
		public readonly int Token = token;
		public readonly float Score = score;
		public int Child = None;
		public int Sibling = None;
		public bool Ends;
	}

	public Lexicon(string path) {
		foreach (string line in File.ReadLines(path)) {
			int space = line.LastIndexOf(' ');

			if (space > 0) _ids[line[..space]] = _ids.Count;
		}

		_pieces = [.. _ids.Keys];
		_starts = Array.ConvertAll(_pieces, static piece => piece[0] == Boundary);

		foreach ((float boost, string words) in Known)
			foreach (Range range in words.AsSpan().Split(' ')) Add(words.AsSpan()[range], boost);
	}

	public int Count => _pieces.Length;

	public ReadOnlySpan<char> this[int token] => _pieces[token];

	private void Add(ReadOnlySpan<char> word, float boost) {
		int at = 0;
		bool first = true;

		foreach (Range range in word.Split('-')) {
			int token = _ids[first ? $"{Boundary}{word[range]}" : word[range].ToString()];
			int next = Follow(at, token);
			first = false;

			if (next == None) {
				next = _nodes.Count;
				_nodes.Add(new Node(token, _nodes[at].Score + boost) { Sibling = _nodes[at].Child });
				CollectionsMarshal.AsSpan(_nodes)[at].Child = next;
			}

			at = next;
		}

		CollectionsMarshal.AsSpan(_nodes)[at].Ends = true;
	}

	private int Follow(int node, int token) {
		for (int child = _nodes[node].Child; child != None; child = _nodes[child].Sibling)
			if (_nodes[child].Token == token) return child;

		return None;
	}

	public float Owed(int node) => node <= 0 || _nodes[node].Ends ? 0f : _nodes[node].Score;

	public int Next(int node, int token) => _starts[token] ? Follow(0, token) : node > 0 ? Follow(node, token) : None;

	public void Score(int node, Span<float> bonuses) {
		float started = -Owed(node);
		float continued = node > 0 ? -_nodes[node].Score : 0f;

		for (int token = 0; token < bonuses.Length; token++) bonuses[token] = _starts[token] ? started : continued;

		for (int child = _nodes[0].Child; child != None; child = _nodes[child].Sibling) bonuses[_nodes[child].Token] += _nodes[child].Score;

		if (node <= 0) return;

		for (int child = _nodes[node].Child; child != None; child = _nodes[child].Sibling) bonuses[_nodes[child].Token] += _nodes[child].Score;
	}
}
