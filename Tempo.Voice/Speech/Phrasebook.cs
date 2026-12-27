using System.Numerics.Tensors;

namespace Tempo.Voice.Speech;

internal sealed class Phrasebook
{
	private const int LongestPhrase = 24;
	private const float Never = -1e9f;

	private static readonly string[] Phrases = [
		"skip", "skip it", "skip this", "skip this song", "skip song", "skip that", "next", "next song", "next track", "next one", "next please", "play the next song", "play next song", "go to the next song", "change the song", "change song",
		"go back", "back", "previous", "previous song", "previous track", "last song", "play the last song", "play the previous song", "go back a song",
		"pause", "pause it", "pause this", "pause the music", "pause music", "pause the song", "stop", "stop it", "stop the music", "stop music", "stop playing", "shut up",
		"play", "resume", "continue", "keep playing", "unpause", "play music", "play the music", "play some music", "start the music", "start playing", "carry on",
		"mute", "mute it", "mute this", "mute the music", "mute music", "mute the volume", "mute volume", "unmute", "unmute it",
		"louder", "quieter", "volume up", "volume down", "turn it up", "turn it down", "turn up", "turn down", "turn this up", "turn this down", "turn up the volume", "turn down the volume", "turn the volume up", "turn the volume down", "turn the music up", "turn the music down", "turn up the music", "turn down the music", "raise the volume", "raise volume", "lower the volume", "lower volume", "increase the volume", "increase volume", "decrease the volume", "decrease volume", "reduce the volume", "max volume", "too loud", "too quiet",
		"shuffle", "shuffle on", "shuffle off", "turn on shuffle", "turn off shuffle", "turn shuffle on", "turn shuffle off", "repeat", "repeat this", "repeat this song", "repeat off", "turn off repeat", "turn on repeat", "loop", "loop this", "loop this song",
		"like this", "like this song", "like this track", "like", "i like this", "i like this song", "i love this song", "love this", "love this song", "save this", "save this song", "save song", "add this to my liked songs", "add to my liked songs", "add to liked songs", "add this song to my liked songs", "unlike this", "unlike this song", "unlike", "remove this from my liked songs", "remove from my liked songs",
		"what song is this", "what's this song", "what's this", "what's playing", "what is this song", "what is this", "what's playing right now", "what's this song called", "who is this", "who's this", "who sings this", "who sings this song", "who is singing", "name this song", "what album is this",
		"show me the lyrics", "show the lyrics", "show lyrics", "lyrics", "open the queue", "show the queue", "show me the queue", "open queue", "show queue", "queue", "clear the queue", "clear queue", "what's next", "what's in the queue",
		"play my liked songs", "play liked songs", "shuffle my liked songs", "play my favourites", "open my liked songs", "play the dj", "play dj", "play my dj", "start the dj", "start dj", "put on the dj", "put the dj on", "turn on the dj", "dj",
		"restart", "restart this song", "restart the song", "play it again", "play this again", "play that again", "start over", "from the top", "go home", "home", "settings", "open settings", "never mind", "cancel", "forget it", "follow this artist", "unfollow this artist", "follow artist", "open this artist", "open this album", "go to the artist", "go to the album",
	];

	private readonly Lexicon _lexicon;
	private readonly int[][] _spellings;
	private readonly int[][] _names;
	private readonly int[] _marks;

	public Phrasebook(Lexicon lexicon) {
		_lexicon = lexicon;
		_spellings = new int[Phrases.Length * 2][];
		Span<int> tokens = stackalloc int[2 * LongestPhrase];

		for (int i = 0; i < _spellings.Length; i++) _spellings[i] = lexicon.Split(Phrases[i / 2], i % 2 != 0, tokens).ToArray();

		_names = [lexicon.Split(Lexicon.WakeWord, false, tokens).ToArray(), lexicon.Split(Lexicon.WakeWord, true, tokens).ToArray()];
		_marks = [.. Enumerable.Range(0, lexicon.Count).Where(lexicon.IsMark)];
	}

	public string Match(ReadOnlySpan<float> scores, out float cost) {
		int width = _lexicon.Count;
		int steps = scores.Length / width;
		Span<float> quiet = stackalloc float[steps];
		float free = 0f;

		for (int step = 0; step < steps; step++) {
			ReadOnlySpan<float> row = scores.Slice(step * width, width);
			quiet[step] = row[_lexicon.Blank];

			foreach (int mark in _marks) quiet[step] = MathF.Max(quiet[step], row[mark]);

			free += TensorPrimitives.Max(row);
		}

		int best = 0;
		float highest = Never;

		for (int i = 0; i < _spellings.Length; i++)
			if (Align(scores, quiet, _spellings[i]) is var score && score > highest) (best, highest) = (i, score);

		cost = free - highest;
		return Phrases[best / 2];
	}

	public float Find(ReadOnlySpan<float> scores, out int first, out int last) {
		int width = _lexicon.Count;
		int steps = scores.Length / width;
		Span<float> free = stackalloc float[steps];

		for (int step = 0; step < steps; step++) free[step] = TensorPrimitives.Max(scores.Slice(step * width, width));

		float highest = Never;
		(first, last) = (0, 0);

		foreach (int[] name in _names)
			if (Seek(scores, free, name, out int start, out int end) is var score && score > highest) (first, last, highest) = (start, end, score);

		return TensorPrimitives.Sum(free) - highest;
	}

	private float Seek(ReadOnlySpan<float> scores, ReadOnlySpan<float> free, ReadOnlySpan<int> tokens, out int first, out int last) {
		Span<(float Score, int First, int Last)> path = stackalloc (float, int, int)[(2 * tokens.Length) + 1];
		path.Fill((Never, 0, 0));
		path[0].Score = 0f;

		for (int step = 0; step < free.Length; step++) {
			ReadOnlySpan<float> row = scores.Slice(step * _lexicon.Count, _lexicon.Count);

			for (int i = path.Length - 1; i >= 0; i--) {
				if (i > 0 && path[i - 1].Score > path[i].Score) path[i] = path[i - 1];

				if ((i & 1) != 0 && i > 1 && tokens[i / 2] != tokens[(i / 2) - 1] && path[i - 2].Score > path[i].Score) path[i] = path[i - 2];

				if (i == 1 && path[1].First == 0) path[1].First = step + 1;

				if ((i & 1) != 0) path[i].Last = step;

				path[i].Score += (i & 1) != 0 ? row[tokens[i / 2]] : i == 0 || i == path.Length - 1 ? free[step] : row[_lexicon.Blank];
			}
		}

		ref (float Score, int First, int Last) best = ref path[^1].Score > path[^2].Score ? ref path[^1] : ref path[^2];
		(first, last) = (best.First - 1, best.Last);
		return best.Score;
	}

	private float Align(ReadOnlySpan<float> scores, ReadOnlySpan<float> quiet, ReadOnlySpan<int> tokens) {
		Span<float> path = stackalloc float[(2 * LongestPhrase) + 1];
		path = path[..((2 * tokens.Length) + 1)];
		path.Fill(Never);
		path[0] = 0f;

		for (int step = 0; step < quiet.Length; step++) {
			ReadOnlySpan<float> row = scores.Slice(step * _lexicon.Count, _lexicon.Count);

			for (int i = path.Length - 1; i >= 0; i--) {
				float score = path[i];

				if (i > 0) score = MathF.Max(score, path[i - 1]);

				if ((i & 1) != 0 && i > 1 && tokens[i / 2] != tokens[(i / 2) - 1]) score = MathF.Max(score, path[i - 2]);

				path[i] = score + ((i & 1) != 0 ? row[tokens[i / 2]] : quiet[step]);
			}
		}

		return MathF.Max(path[^1], path[^2]);
	}
}
