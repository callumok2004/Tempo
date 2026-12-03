using Tempo.Common.Spotify;

namespace Tempo.Shell.Services;

public static class Playback
{
	public static bool IsCurrent(string uri) => Player.GetTrack()?.Uri == uri || Player.GetContextUri() == uri;

	public static bool IsPlaying(string uri) => IsCurrent(uri) && Player.GetState() == PlaybackState.Playing;

	public static void Toggle(Entity entity) => Toggle(entity.Uri);

	public static void Toggle(string uri) {
		if (IsCurrent(uri)) Player.TogglePause();
		else Player.Play(uri);
	}
}
