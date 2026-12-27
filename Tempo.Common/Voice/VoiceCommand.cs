using Tempo.Common.Spotify;

namespace Tempo.Common.Voice;

public enum VoiceAction : byte
{
	None,
	Cancel,
	Next,
	Previous,
	Pause,
	Resume,
	Restart,
	Seek,
	SeekTo,
	ChangeVolume,
	SetVolume,
	Mute,
	Unmute,
	Save,
	Unsave,
	Shuffle,
	Unshuffle,
	RepeatTrack,
	RepeatAll,
	RepeatOff,
	Identify,
	Lyrics,
	Play,
	PlayLiked,
	PlayDj,
	Queue,
	ShowQueue,
	ClearQueue,
	AddToPlaylist,
	FollowArtist,
	UnfollowArtist,
	Search,
	Open,
	OpenLiked,
	OpenArtist,
	OpenAlbum,
	Home,
	Settings,
}

public readonly record struct VoiceCommand(VoiceAction Action, string Text = "", int Amount = 0, EntityKind? Kind = null, bool Shuffled = false, bool Partial = false);
