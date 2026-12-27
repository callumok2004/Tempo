using System.Collections.Frozen;

using Tempo.Core;

namespace Tempo.Voice.Commands;

internal static class Vocabulary
{
	private const int ShortestGuess = 5;

	private static readonly string[] Keys = ["shuffle", "repeat", "rewind", "forward", "volume", "lyrics", "resume", "previous", "unmute", "pause", "queue", "louder", "quieter", "follow", "crank", "skip", "remove", "playlist"];
	private static readonly (string Misheard, string Meant)[] Misheard = [("cube", "queue"), ("cute", "queue"), ("wine", "rewind"), ("wind", "rewind"), ("art", "heart"), ("hard", "heart"), ("hart", "heart"), ("had", "heart"), ("heard", "heart"), ("pores", "pause"), ("pours", "pause"), ("moot", "mute"), ("newt", "mute"), ("route", "mute"), ("follower", "follow"), ("raw", "please"), ("unpaws", "unpause"), ("unposed", "unpause"), ("unpoles", "unpause"), ("unpose", "unpause"), ("posit", "pause"), ("value", "volume"), ("valium", "volume"), ("was", "what"), ("queu", "queue")];

	private static readonly string[] Units = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
	private static readonly string[] Tens = ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

	private static readonly FrozenDictionary<string, Word>.AlternateLookup<ReadOnlySpan<char>> Words = Build().GetAlternateLookup<ReadOnlySpan<char>>();

	public static Word Find(ReadOnlySpan<char> text) => Words.TryGetValue(text, out Word word) ? word : int.TryParse(text, out _) ? Word.Number : Word.None;

	public static Word Guess(ReadOnlySpan<char> text) {
		foreach ((string misheard, string meant) in Misheard)
			if (text.SequenceEqual(misheard)) return Find(meant);

		if (text.Length < ShortestGuess) return Word.None;

		foreach (string key in Keys) {
			if (text.StartsWith(key)) return Find(key) | Find(text[key.Length..]);

			if (text.EndsWith(key) || Similarity.Distance(text, key) <= (key.Length >= 7 ? 2 : 1)) return Find(key);
		}

		return Word.None;
	}

	public static int Value(ReadOnlySpan<char> text) {
		if (int.TryParse(text, out int number)) return number;

		for (int i = 0; i < Units.Length; i++)
			if (text.SequenceEqual(Units[i])) return i;

		for (int i = 0; i < Tens.Length; i++)
			if (text.SequenceEqual(Tens[i])) return (i + 2) * 10;

		return text.SequenceEqual("hundred") ? 100 : 0;
	}

	private static FrozenDictionary<string, Word> Build() {
		Dictionary<string, Word> words = [];

		foreach ((Word word, string list) in (ReadOnlySpan<(Word, string)>)[
			(Word.Filler, "hey hi hello ok okay yo oh ooh um uh er ah eh can could would will you ya your u i im ill id me my mine a an the just right then so well lets let us we were wanna want wants need gonna going of is are do does did be been being and at with for from in into as here there too really actually maybe got get gets have has had give gimme fancy bit fucking fucker fuck fuckin freaking bloody damn goddamn bitch bitches ass arse shitty motherfucker cunt dickhead dumb stupid stupidass legend instead already if when it's its s t re ve ll d m rather along how about kind some stand run page absolutely totally definitely honestly literally genuinely seriously quickly quick any should must think please pls dear"),
			(Word.Polite, "please pls thanks thank cheers mate bro bruv dude fam ta"),
			(Word.Play, "play plays played playing plate place pay lay clay hear listen blast spin"),
			(Word.Put, "put stick chuck throw bang whack bung pop shove slap drop lob sling"),
			(Word.On, "on"),
			(Word.Off, "off disable disabled unshuffle"),
			(Word.Up, "up raise raised increase higher crank boost more bump"),
			(Word.Down, "down lower lowered decrease reduce reduced less drop dial"),
			(Word.Next, "next skip skips skipped skipping skipper pass change switch forward"),
			(Word.Different, "another different else new"),
			(Word.Previous, "previous previously before prior earlier"),
			(Word.Last, "last"),
			(Word.Back, "back backward backwards"),
			(Word.Pause, "pause paused pausing paul paws pose stop stopped stops halt freeze shush hush silence shut hold wait hang kill enough quit"),
			(Word.Resume, "resume resumed resumes continue unpause unpaused carry keep start started unfreeze"),
			(Word.Again, "again replay restart restarted once rerun redo"),
			(Word.Beginning, "beginning top scratch start over"),
			(Word.Save, "save saved saves safe like likes liked love loved loves heart hearted favourite favorite favourites favorites bookmark"),
			(Word.Liked, "liked likes library favourites favorites favourite favorite collection saved"),
			(Word.Remove, "remove removed take taken delete deleted unlike unliked unsave unsaved unheart unfavourite unfavorite rid kick"),
			(Word.Not, "not dont never no isnt wasnt cant cannot"),
			(Word.This, "this that it these current one thing them him"),
			(Word.Song, "song songs track tracks tune tunes one jam number"),
			(Word.Volume, "volume volumes sound noise loudness lume level audio"),
			(Word.Loud, "loud louder"),
			(Word.Quiet, "quiet quieter softer soft lower"),
			(Word.Mute, "mute muted silence"),
			(Word.Unmute, "unmute unmuted"),
			(Word.Shuffle, "shuffle shuffled shuffles shuffling shovel random randomise randomize randomly"),
			(Word.Repeat, "repeat repeats repeated repeating loop looped looping loops"),
			(Word.Queue, "queue queued queues q cue cued line"),
			(Word.What, "what whats who whos which name identify tell"),
			(Word.Playing, "playing called name named listening sings singing sing plays title"),
			(Word.Lyrics, "lyrics lyric words karaoke"),
			(Word.Forward, "forward forwards ahead"),
			(Word.Rewind, "rewind rewound back backwards"),
			(Word.Second, "second seconds secs sec"),
			(Word.Minute, "minute minutes mins min"),
			(Word.Percent, "percent percentage cent per"),
			(Word.Little, "bit little touch slightly tad smidge notch wee tiny"),
			(Word.Lots, "lot lots loads way much tons massively"),
			(Word.Most, "max maximum full fullest highest blast"),
			(Word.Least, "min minimum lowest"),
			(Word.Half, "half halfway"),
			(Word.Too, "too"),
			(Word.Search, "search find look lookup"),
			(Word.Open, "open show go bring pull take see view display"),
			(Word.Home, "home homepage"),
			(Word.Settings, "settings setting preferences options"),
			(Word.Artist, "artist artists band singer rapper group"),
			(Word.Album, "album albums record lp"),
			(Word.Playlist, "playlist playlists play-list"),
			(Word.Music, "music something anything stuff tunes songs"),
			(Word.All, "all everything whole"),
			(Word.Add, "add added adds put stick chuck throw bung pop shove move save lob lobbed lab sling"),
			(Word.To, "to in into onto from"),
			(Word.By, "by"),
			(Word.Follow, "follow followed unfollow unfollowed subscribe"),
			(Word.Cancel, "cancel nevermind forget ignore abort"),
			(Word.Dj, "dj djay djays dja djs deejay dejay deja dej deejays"),
			(Word.Good, "banger bangers slaps bop bops fire goated"),
			(Word.Bad, "shit shite sucks suck hate hated crap garbage rubbish awful trash boring terrible dreadful wank"),
			(Word.Turn, "turn turned turns set crank dial make bring"),
			(Word.Number, "hundred"),
		]) {
			foreach (string text in list.Split(' ')) words[text] = words.GetValueOrDefault(text) | word;
		}

		foreach (string text in (ReadOnlySpan<string>)[.. Units, .. Tens]) words[text] = words.GetValueOrDefault(text) | Word.Number;

		return words.ToFrozenDictionary();
	}
}
