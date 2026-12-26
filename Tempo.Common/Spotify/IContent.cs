namespace Tempo.Common.Spotify;

public enum AudioFormat : byte
{
	OggVorbis96 = 0,
	OggVorbis160 = 1,
	OggVorbis320 = 2,
	Mp3_256 = 3,
	Mp3_320 = 4,
	Mp3_160 = 5,
	Mp3_96 = 6,
	Mp3_160Encrypted = 7,
	Aac24 = 8,
	Aac48 = 9,
	Flac = 16,
}

public sealed record AudioFile(byte[] FileId, AudioFormat Format);

public sealed record TrackInfo(string Uri, byte[] Gid, string Name, string Album, string[] Artists, TimeSpan Duration, string? CoverUrl, AudioFile[] Files)
{
	public string[] ArtistUris { get; init; } = [];

	public string? AlbumUri { get; init; }
}

public interface IContent
{
	Task<TrackInfo> GetTrackAsync(string uri, CancellationToken cancellation);
	Task<ProfilePage> GetProfilePageAsync(string uri, CancellationToken cancellation);
	Task<Lyrics?> GetLyricsAsync(TrackInfo track, CancellationToken cancellation);
	Task<string[]> GetAutoplayAsync(string contextUri, string trackUri, CancellationToken cancellation);
	Task<string?> GetPlaylistAttributeAsync(string playlistUri, string key, CancellationToken cancellation);
	Task<string[]> GetRootlistAsync(CancellationToken cancellation);
	Task ChangeRootlistAsync(string[] playlistUris, bool add, CancellationToken cancellation);
	Task<AccountAudio> GetAccountAudioAsync(string deviceId, CancellationToken cancellation);
	Task WriteStreamingQualityAsync(string deviceId, int quality, CancellationToken cancellation);
	Task WritePlaybackSettingsAsync(bool gapless, bool crossfade, int crossfadeMs, CancellationToken cancellation);
	Task MovePlaylistAsync(string uri, string targetUri, bool after, CancellationToken cancellation);
}
