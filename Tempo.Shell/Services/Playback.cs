using Tempo.Common.Spotify;

namespace Tempo.Shell.Services;

public static class Playback
{
	public static bool IsCurrent(string uri) => Player.GetTrack()?.Uri == uri || IsContext(uri);

	public static bool IsContext(string uri) => Player.GetContextUri() is { } context && (context == uri || (IsLikedSongs(context) && IsLikedSongs(uri)) || (PlaylistId(context) is { Length: > 0 } id && id.SequenceEqual(PlaylistId(uri))));

	private static bool IsLikedSongs(string uri) => uri.EndsWith(":collection", StringComparison.Ordinal) || uri.EndsWith(":collection:tracks", StringComparison.Ordinal);

	private static ReadOnlySpan<char> PlaylistId(string uri) => uri.LastIndexOf(":playlist:", StringComparison.Ordinal) is var index and >= 0 ? uri.AsSpan(index + 10) : default;

	public static bool IsPlaying(string uri) => IsCurrent(uri) && Player.GetState() == PlaybackState.Playing;

	public static void Toggle(Entity entity) => Toggle(entity.Uri);

	public static void Toggle(string uri) {
		if (IsCurrent(uri)) Player.TogglePause();
		else Player.Play(uri);
	}
}
