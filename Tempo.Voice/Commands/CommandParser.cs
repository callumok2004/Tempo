using Tempo.Common.Spotify;
using Tempo.Common.Voice;

namespace Tempo.Voice.Commands;

internal static class CommandParser
{
	private const int VolumeStep = 10;
	private const int SmallVolumeStep = 5;
	private const int LargeVolumeStep = 25;
	private const int SeekStep = 15;

	private const int LongestLead = 12;

	private const Word Loose = Word.Filler | Word.Polite | Word.To;
	private const Word NotDj = Word.Playlist | Word.Album | Word.Queue | Word.Search | Word.Follow | Word.Shuffle | Word.Repeat | Word.Lyrics | Word.Volume | Word.Loud | Word.Bad;
	private const Word Noun = Word.This | Word.Song | Word.Music;
	private const Word Controls = Word.Shuffle | Word.Repeat | Word.Volume | Word.Loud | Word.Quiet | Word.Lyrics;

	public static VoiceCommand Read(ReadOnlySpan<char> text, int start, int end, out bool addressed) {
		ReadOnlySpan<char> after = text[end..].Trim();
		addressed = !IsIdle(after);

		if (addressed) return Parse(after);

		ReadOnlySpan<char> before = text[..start].Trim();
		int words = 0;

		for (int i = before.Length - 1; i >= 0; i--)
			if (before[i] == ' ' && ++words == LongestLead) return Parse(before[(i + 1)..]);

		return Parse(before);
	}

	private static bool IsIdle(ReadOnlySpan<char> text) {
		Phrase phrase = Phrase.Read(text, stackalloc Range[Phrase.MaxWords], stackalloc Word[Phrase.MaxWords]);
		return phrase.Only(Word.Filler | Word.Polite) && FindDj(phrase, out _) < 0;
	}

	public static VoiceCommand Parse(ReadOnlySpan<char> text) {
		Span<Range> ranges = stackalloc Range[Phrase.MaxWords];
		Span<Word> words = stackalloc Word[Phrase.MaxWords];
		VoiceCommand command = Parse(Phrase.Read(text, ranges, words));

		return command.Action == VoiceAction.None && Phrase.Repair(text, ranges, words, out Phrase repaired) ? Parse(repaired) : command;
	}

	private static VoiceCommand Parse(Phrase phrase) {
		if (phrase.Length == 0) return default;

		if (phrase.Has(Word.Cancel) && phrase.Unknown <= 1 || phrase.Follows("never", "mind") || phrase.Follows("stop", "listening")) return new(VoiceAction.Cancel);

		if (phrase.Unknown == 0 && phrase.Has(Word.Resume) && (phrase.HasText("playing") || phrase.HasText("music")) && phrase.Has(Word.Again)) return new(VoiceAction.Resume);

		if (ReadDj(phrase) is { Action: not VoiceAction.None } dj) return dj;

		if (ReadRequest(phrase) is { Action: not VoiceAction.None } request) return request;

		return phrase.Unknown > 1 + (phrase.Length / 6) ? default : ReadControl(phrase);
	}

	private static Phrase Lead(Phrase phrase) {
		int start = 0;

		while (start < phrase.Length && ((phrase[start] & (Word.Filler | Word.Polite)) != 0 || (phrase[start] & Word.To) != 0 && start > 0 || phrase.At(start).SequenceEqual("like") && phrase.At(start - 1) is "would" or "id" or "d")) start++;

		if ((phrase[start] & Word.Resume) != 0 && (phrase[start + 1] & Word.Play) != 0) start++;

		if ((phrase[start] & Word.Open) != 0 && phrase.At(start).SequenceEqual("go") && (phrase[start + 1] & (Word.Play | Word.Search)) != 0) start++;

		return phrase[start..];
	}

	private static VoiceCommand ReadDj(Phrase phrase) {
		int at = FindDj(phrase, out int length);

		if (at < 0 || phrase.At(at + length).SequenceEqual("paul") || phrase.Has(NotDj) || phrase[..at].Has(Word.What)) return default;

		if (phrase.Has(Word.Turn) && phrase.Has(Word.Up | Word.Down) && !phrase.Has(Word.On) || phrase.Has(Word.Next) && !phrase.Has(Word.To | Word.Play)) return default;

		for (int i = 0; i < phrase.Length; i++)
			if (phrase[i] == Word.None && (i < at || i >= at + length) && !IsAboutDj(phrase.At(i))) return default;

		Phrase lead = Lead(phrase);
		bool stop = (lead[0] & (Word.Pause | Word.Remove)) != 0 && lead.At(0) is not ("wait" or "hold") && lead.At(1) is not ("me" or "us");

		return new(stop || phrase.Has(Word.Off) ? VoiceAction.Pause : VoiceAction.PlayDj);
	}

	private static bool IsAboutDj(ReadOnlySpan<char> word) => word is "ai" or "spotify" or "spotifys" or "mode" or "time" or "pick" or "choose" or "decide" or "cook" or "load" or "launch" or "hit" or "ask" or "wheres" or "work" or "do" or "but" or "x" or "p";

	private static int FindDj(Phrase phrase, out int length) {
		length = 1;

		for (int i = 0; i < phrase.Length; i++) {
			if ((phrase[i] & Word.Dj) != 0) return i;

			if (phrase.At(i) is not ("d" or "de" or "dee" or "j")) continue;

			if (phrase.At(i + 1) is "j" or "jay" or "ja") {
				length = 2;
				return i;
			}

			if (phrase.At(i + 1) is "mode" || i > 0 && phrase.At(i - 1) is "the" or "my" or "on" && (i == phrase.Length - 1 || phrase[(i + 1)..].Only(Word.Polite))) return i;
		}

		return -1;
	}

	private static VoiceCommand ReadRequest(Phrase whole) {
		Phrase phrase = Lead(whole);
		Word verb = phrase[0];

		if ((verb & Word.Queue) != 0 && phrase.At(0) is not "line") {
			Phrase rest = phrase[1..].TrimStart(Word.Up);
			return rest.Unknown > 0 || rest.Length > 0 && !rest.Only(Noun | Loose | Word.What | Word.Open) ? Request(VoiceAction.Queue, rest) : rest.Length == 0 ? new(VoiceAction.ShowQueue, Partial: true) : new(VoiceAction.ShowQueue);
		}

		if ((verb & Word.Add) != 0 && ReadAdd(phrase) is { Action: not VoiceAction.None } add) return add;

		if ((verb & Word.Play) != 0) {
			Phrase rest = phrase[1..];

			if ((rest[0] & Word.To) != 0 && phrase.At(0).SequenceEqual("listen")) rest = rest[1..];

			return ReadPlay(rest);
		}

		if ((verb & Word.Put) != 0) {
			if ((phrase[1] & Word.On) != 0) return ReadPlay(phrase[2..]);

			Phrase polite = phrase.TrimEnd(Word.Polite);

			if ((polite[polite.Length - 1] & Word.On) != 0) return ReadPlay(polite[1..^1]);
		}

		if ((verb & Word.Shuffle) != 0 && phrase[1..] is var shuffled && (shuffled.Unknown > 0 || shuffled.Has(Word.Play) || IsLiked(shuffled))) return ReadPlay(shuffled.TrimStart(Word.Play)) with { Shuffled = true };

		if ((verb & Word.Search) != 0) {
			Phrase rest = phrase[1..].TrimStart(Loose | Word.Up);
			return rest.Length == 0 ? new(VoiceAction.Search, Partial: true) : Request(VoiceAction.Search, rest);
		}

		if ((verb & Word.Follow) != 0) return phrase.Unknown == 0 ? new(phrase.At(0).StartsWith("un") ? VoiceAction.UnfollowArtist : VoiceAction.FollowArtist) : default;

		if ((verb & Word.Open) != 0) return ReadOpen(phrase);

		return phrase.Unknown > 0 && IsAskingFor(whole[..^phrase.Length]) ? Request(VoiceAction.Play, phrase) : default;
	}

	private static bool IsAskingFor(Phrase lead) => lead.Length > 1 && lead.At(lead.Length - 1) is "some" && lead.At(lead.Length - 2) is "please" or "gimme" or "me" or "get" or "want" or "need" or "fancy" or "have";

	private static VoiceCommand ReadAdd(Phrase phrase) {
		int to = phrase.LastIndexOf(Word.To);

		if (to < 0 && (phrase.TrimEnd(Word.Polite) is var named && (named[named.Length - 1] & Word.Playlist) != 0)) to = phrase.IndexOf(Word.On, 2);

		if (to < 0 || to == phrase.Length - 1) return phrase.Unknown > 0 && phrase.At(0).SequenceEqual("add") && to == phrase.Length - 1 ? new(VoiceAction.AddToPlaylist, Partial: true) : default;

		Phrase subject = phrase[1..to];
		Phrase target = phrase[(to + 1)..].TrimStart(Word.Filler).TrimEnd(Word.Polite);

		if (IsLiked(target)) return new(VoiceAction.Save);

		if (target.Length > 0 && target.Has(Word.Queue) && target.Unknown == 0) return subject.Unknown > 0 ? Request(VoiceAction.Queue, subject) : default;

		if (!subject.Only(Noun | Loose | Word.Playing | Word.Good) || target.Length == 0 || target.Has(Word.Volume)) return default;

		target = target.Length > 2 && (target[0] & Word.Playlist) != 0 && target.At(1) is "called" or "named" ? target[2..] : target.TrimEnd(Word.Playlist);
		return target.Length == 0 ? new(VoiceAction.AddToPlaylist, Partial: true) : new(VoiceAction.AddToPlaylist, target.Text.ToString());
	}

	private static bool IsLiked(Phrase phrase) {
		if (phrase.Has(Word.Liked) && phrase.Unknown == 0) return true;

		for (int i = 0; i + 1 < phrase.Length; i++)
			if (phrase.At(i) is "life" or "light" or "lights" or "white" or "lighted" or "lite" or "like" or "lie" && phrase.At(i + 1) is "songs" or "song" or "zone" or "zones" or "to" or "tracks" or "sons") return true;

		return false;
	}

	private static VoiceCommand ReadPlay(Phrase rest) {
		rest = rest.TrimEnd(Word.Polite);

		if (rest.Length > 2 && rest.At(rest.Length - 2).SequenceEqual("for") && rest.At(rest.Length - 1) is "me" or "us") rest = rest[..^2];

		bool shuffled = rest.Length > 2 && (rest[rest.Length - 1] & Word.Shuffle) != 0;

		if (shuffled) rest = rest[..^1].TrimEnd(Word.On | Word.To);

		Phrase plain = rest.TrimStart(Word.Filler);

		if (rest.Length < 2 && plain.Length == 0) return new(VoiceAction.Resume, Partial: true);

		if (rest.Unknown == 0) {
			if (IsLiked(rest)) return new(VoiceAction.PlayLiked, Shuffled: shuffled);

			if (rest.Has(Controls)) return shuffled ? new(VoiceAction.Shuffle) : default;

			if (rest.Has(Word.Next | Word.Different) && rest.Only(Word.Next | Word.Different | Noun | Loose) && !rest.HasText("thank")) return new(VoiceAction.Next);

			if (rest.Has(Word.Again) && rest.Only(Word.Again | Noun | Loose | Word.Last) || rest.Has(Word.Beginning) && rest.Only(Word.Beginning | Noun | Loose)) return new(rest.Has(Word.Last) ? VoiceAction.Previous : VoiceAction.Restart);

			if (rest.Has(Word.Previous | Word.Last) && rest.Only(Word.Previous | Word.Last | Noun | Loose | Word.Again)) return new(VoiceAction.Previous);

			if (rest.Only(Noun | Loose) && (rest.Has(Word.Music) || rest.Has(Noun) && rest.Length <= 2)) return new(VoiceAction.Resume);
		}
		else if (IsLiked(rest) && rest.Unknown <= 1 && rest.Length <= 4) return new(VoiceAction.PlayLiked, Shuffled: shuffled);

		int end = rest.Length;

		if (rest.Length > 1 && rest.At(end - 1).SequenceEqual("next") && rest.At(end - 2) is not ("you" or "u")) return Request(VoiceAction.Queue, rest[..^1]);

		if (rest.Length > 2 && rest.At(end - 2).SequenceEqual("after") && (rest[end - 1] & Word.This) != 0) return Request(VoiceAction.Queue, rest[..^2]);

		return Request(VoiceAction.Play, rest) with { Shuffled = shuffled };
	}

	private static VoiceCommand Request(VoiceAction action, Phrase rest) {
		rest = rest.TrimEnd(Word.Polite);

		while (rest.Length > 1 && rest.At(0) is "some" or "me" or "us" or "a" or "bit" or "of" or "up") rest = rest[1..];

		EntityKind? kind = null;
		int by = rest.LastIndexOf(Word.By);

		if (rest.Length > 2 && rest.At(0) is "the" or "my" && (rest[1] & (Word.Album | Word.Playlist | Word.Artist | Word.Song)) != 0 && rest.At(1) is not "one") rest = rest[1..];

		if (by > 0 && by < rest.Length - 1 && rest[..by].Only(Word.Music | Word.Song | Word.Filler)) return new(action, rest[(by + 1)..].Text.ToString(), Kind: EntityKind.Artist);

		if (rest.Length > 1 && rest.At(0) is "album" or "playlist" or "artist" or "song" or "track" or "band") {
			kind = KindOf(rest[0]);
			rest = rest[1..];

			if (rest.Length > 1 && rest.At(0) is "called" or "named") rest = rest[1..];
		}
		else if (rest.Length > 1 && rest.At(rest.Length - 1) is "album" or "playlist" or "music" or "songs" or "tunes" or "tracks" or "stuff") {
			kind = rest.At(rest.Length - 1) is "music" or "songs" or "tunes" or "tracks" or "stuff" ? null : KindOf(rest[rest.Length - 1]);
			rest = rest[..^1];

			if (rest.Length > 1 && rest.At(0) is "the" or "my") rest = rest[1..];
		}

		return new(action, rest.Text.ToString(), Kind: kind, Partial: rest.Length == 0 || (rest[rest.Length - 1] & Word.By) != 0 || rest.Length == 1 && rest.At(0) is "the" or "my");
	}

	private static EntityKind KindOf(Word word) => (word & Word.Album) != 0 ? EntityKind.Album : (word & Word.Playlist) != 0 ? EntityKind.Playlist : (word & Word.Artist) != 0 ? EntityKind.Artist : EntityKind.Track;

	private static VoiceCommand ReadOpen(Phrase phrase) {
		Phrase rest = phrase[1..].TrimStart(Loose | Word.Up);

		if (phrase.Has(Word.Next) || rest.Length == 0 || (phrase[0] & Word.Remove) != 0 && phrase.At(1) is not ("me" or "us")) return default;

		if (rest.Unknown == 0) {
			if (rest.Has(Word.Back | Word.Previous | Word.Last | Word.Forward | Word.Volume | Word.Again | Word.Beginning | Word.Down | Word.Up)) return default;

			if (rest.Has(Word.Lyrics)) return new(VoiceAction.Lyrics);

			if (rest.Has(Word.Queue)) return new(VoiceAction.ShowQueue);

			if (rest.Has(Word.Home)) return new(VoiceAction.Home);

			if (rest.Has(Word.Settings)) return new(VoiceAction.Settings);

			if (IsLiked(rest)) return new(VoiceAction.OpenLiked);

			if (rest.Has(Word.Artist)) return new(VoiceAction.OpenArtist);

			if (rest.Has(Word.Album)) return new(VoiceAction.OpenAlbum);

			return default;
		}

		return IsLiked(rest) && rest.Unknown <= 1 ? new(VoiceAction.OpenLiked) : phrase.At(0) is "open" or "show" || phrase.Follows("go", "to") || phrase.Follows("me", "to") || phrase.Follows("bring", "up") || phrase.Follows("pull", "up") ? Request(VoiceAction.Open, rest) : default;
	}

	private static VoiceCommand ReadControl(Phrase phrase) {
		int? number = phrase.ReadNumber();
		bool off = phrase.Has(Word.Off | Word.Not | Word.Pause);

		if (phrase.Has(Word.Second | Word.Minute) && (number is not null || !phrase.Has(Word.Pause)) || phrase.Has(Word.Rewind | Word.Forward) && (number is not null || phrase.HasText("rewind") || phrase.HasText("fast") || phrase.HasText("forward") || phrase.HasText("ahead") || phrase.Has(Word.Little))) {
			if (ReadSeek(phrase, number) is { Action: not VoiceAction.None } seek) return seek;
		}

		if (phrase.Has(Word.Unmute) || phrase.Has(Word.Mute) && phrase.Has(Word.Off | Word.Not) || phrase.Has(Word.Volume) && phrase.Has(Word.Turn) && phrase.Has(Word.On) && number is null) return new(VoiceAction.Unmute);

		if (phrase.Has(Word.Mute) && !phrase.HasText("silence")) return new(VoiceAction.Mute);

		if (phrase.Has(Word.Shuffle)) return new(off ? VoiceAction.Unshuffle : VoiceAction.Shuffle);

		if (phrase.Has(Word.Repeat)) return new(off ? VoiceAction.RepeatOff : phrase.Has(Word.Playlist | Word.Album | Word.All | Word.Queue) ? VoiceAction.RepeatAll : VoiceAction.RepeatTrack);

		if (phrase.Has(Word.Lyrics)) return new(VoiceAction.Lyrics);

		if (ReadVolume(phrase, number) is { Action: not VoiceAction.None } volume) return volume;

		if (phrase.Has(Word.Queue)) return new(phrase.Has(Word.Remove) || phrase.HasText("clear") || phrase.HasText("empty") ? VoiceAction.ClearQueue : VoiceAction.ShowQueue);

		if (phrase.HasText("unlike") || phrase.HasText("unsave") || phrase.HasText("unheart") || phrase.HasText("unfavourite") || phrase.HasText("unfavorite") || phrase.HasText("unliked") || phrase.HasText("unsaved") || phrase.Has(Word.Remove) && (IsLiked(phrase) || phrase.Has(Word.Save))) return new(VoiceAction.Unsave);

		if (IsLiked(phrase) && phrase.Follows("to", "my") && !phrase.Has(Word.Open | Word.Play)) return new(VoiceAction.Save);

		if (IsLiked(phrase) && phrase.Has(Word.Song) && !phrase.Has(Word.This | Word.Add)) return new(VoiceAction.PlayLiked);

		if (phrase.Has(Word.What) && phrase.Has(Word.Next)) return new(VoiceAction.ShowQueue);

		if (phrase.Follows("cant", "stand") || phrase.Has(Word.Bad) && phrase.Has(Noun) || phrase.Has(Word.Not) && phrase.Has(Word.Save | Word.Good) && phrase.Has(Noun)) return new(VoiceAction.Next);

		if (phrase.HasText("pass") && phrase.Has(Word.Music)) return new(VoiceAction.Pause);

		if (phrase.Has(Word.Next) && !phrase.Has(Word.Back) || phrase.Has(Word.Different) && phrase.Has(Noun) || phrase.Follows("move", "on") || phrase.Follows("not", "this") || phrase.Has(Word.Remove) && phrase.Has(Word.Off)) return new(VoiceAction.Next, Amount: phrase.Has(Word.Song) && number is > 1 and <= 20 ? number.Value : 1);

		if (phrase.Has(Word.Save) && phrase.Has(Word.This | Word.Song) && (phrase.Unknown == 0 || phrase.Has(Word.Song)) || phrase.Follows("a", "tune") || phrase.Has(Word.Good) && phrase.Has(Word.This) || phrase.Has(Word.Add) && phrase.Has(Word.Liked) || phrase.Has(Word.This | Word.Add) && IsLiked(phrase) || phrase.HasText("save")) return new(VoiceAction.Save);

		if (phrase.Has(Word.What) && phrase.Has(Word.Song | Word.This | Word.Playing | Word.Artist | Word.Album)) return new(VoiceAction.Identify);

		if (phrase.Follows("go", "on") || phrase.Has(Word.Turn) && phrase.Has(Word.On)) return new(VoiceAction.Resume);

		if (phrase.Follows("run", "it") || phrase.Has(Word.Again) || phrase.Follows("more", "time") || phrase.Has(Word.Beginning) && phrase.HasText("over") || phrase.HasText("beginning") || phrase.Follows("the", "top") || phrase.Follows("the", "start") || phrase.HasText("scratch")) return new(VoiceAction.Restart);

		if (phrase.Has(Word.Back | Word.Previous) || phrase.Has(Word.Last) && phrase.Has(Word.Song)) return new(VoiceAction.Previous);

		if (phrase.Has(Word.Resume)) return phrase.HasText("stop") ? new(VoiceAction.Pause) : new(VoiceAction.Resume);

		return phrase.Has(Word.Pause | Word.Quiet) || phrase.Has(Word.Turn) && phrase.Has(Word.Off) ? new(VoiceAction.Pause) : default;
	}

	private static VoiceCommand ReadSeek(Phrase phrase, int? number) {
		bool minutes = phrase.Has(Word.Minute);
		int amount = number ?? (phrase.Has(Word.Second | Word.Minute) && !phrase.Has(Word.Little) ? 0 : SeekStep);

		if (minutes) {
			int minute = phrase.IndexOf(Word.Minute);
			amount = ((phrase[..minute].ReadNumber() ?? 1) * 60) + (phrase[(minute + 1)..].ReadNumber() ?? (phrase[(minute + 1)..].Has(Word.Half) ? 30 : 0));
		}

		bool timed = phrase.Has(Word.Second | Word.Minute);
		int to = phrase.IndexOf(Word.To);

		if (timed && to >= 0 && phrase.At(to).SequenceEqual("to") && !phrase.HasText("by") && amount > 0) return new(VoiceAction.SeekTo, Amount: amount);

		if (phrase.Has(Word.Song) && !timed && !phrase.HasText("rewind")) return default;

		if (amount == 0) return timed ? new(VoiceAction.Seek, Amount: SeekStep, Partial: true) : default;

		if (phrase.Has(Word.Rewind)) return timed || number is not null || phrase.HasText("rewind") || phrase.Has(Word.Little) ? new(VoiceAction.Seek, Amount: -amount) : default;

		return phrase.Has(Word.Forward | Word.Next) ? new(VoiceAction.Seek, Amount: amount) : default;
	}

	private static VoiceCommand ReadVolume(Phrase phrase, int? number) {
		bool named = phrase.Has(Word.Volume);
		bool turned = phrase.Has(Word.Turn) && phrase.Has(Word.Up | Word.Down);
		bool loudness = phrase.Has(Word.Loud) || phrase.HasText("quieter") || phrase.HasText("softer") || phrase.HasText("lower") || phrase.Has(Word.Quiet) && phrase.Has(Word.Too);

		if (phrase.Follows("cant", "hear")) return new(VoiceAction.ChangeVolume, Amount: VolumeStep);

		if (!named && !turned && !loudness && !phrase.Has(Word.Percent) && !(phrase.Has(Word.This) && phrase.Has(Word.Up | Word.Down) && phrase.Unknown == 0 && !phrase.Has(Word.Song))) return default;

		if (phrase.Has(Word.Song) && !named && !turned && !loudness) return default;

		bool down = phrase.Has(Word.Down) && !phrase.Has(Word.Up) || phrase.HasText("quieter") || phrase.HasText("softer") || phrase.HasText("quiet") && !phrase.Has(Word.Too) || phrase.Has(Word.Loud) && phrase.Has(Word.Too);

		if (phrase.Has(Word.Not) && phrase.HasText("loud")) down = false;

		if (number is { } value) {
			bool relative = phrase.Has(Word.By) || !phrase.Has(Word.Percent) && !phrase.Has(Word.To) && phrase.Has(Word.Up | Word.Down) && value <= 25;
			return relative ? new(VoiceAction.ChangeVolume, Amount: down ? -value : value) : new(VoiceAction.SetVolume, Amount: Math.Clamp(value, 0, 100));
		}

		if (phrase.Has(Word.Most) || phrase.Follows("the", "way") && phrase.Has(Word.Up | Word.Down)) return new(VoiceAction.SetVolume, Amount: down ? 0 : 100);

		if (phrase.Has(Word.Least)) return new(VoiceAction.SetVolume, Amount: 5);

		if (phrase.Has(Word.Half)) return new(VoiceAction.SetVolume, Amount: 50);

		if (phrase.Has(Word.Off) && named) return new(VoiceAction.Mute);

		if (!phrase.Has(Word.Up | Word.Down | Word.Loud | Word.Quiet)) return named && phrase.Has(Word.Turn) ? new(VoiceAction.ChangeVolume, Partial: true) : default;

		int step = phrase.Has(Word.Lots) ? LargeVolumeStep : phrase.Has(Word.Little) ? SmallVolumeStep : VolumeStep;
		return new(VoiceAction.ChangeVolume, Amount: down ? -step : step);
	}
}
