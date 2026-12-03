namespace Tempo.Common.Spotify;

public enum PlaybackState : byte
{
	Stopped,
	Loading,
	Playing,
	Paused,
}

public interface IPlayer
{
	void Play(string uri);
	void PlayContext(string contextUri, string trackUri, IReadOnlyList<string> trackUris);
	void TogglePause();
	void Next();
	void Previous();
	void SetShuffle(bool enabled);
	void Stop();
	void Seek(TimeSpan position);
	void SetVolume(float volume);
	void SetAudioSettings(AudioSettings settings);
	bool HasKey();
	void SetKey(string key);

	PlaybackState GetState();
	TrackInfo? GetTrack();
	string? GetContextUri();
	TrackInfo[] GetPreviousTracks();
	TrackInfo[] GetUpcomingTracks();
	void AddToQueue(string uri);
	TimeSpan GetPosition();
	float GetVolume();
	string? GetError();
	string? GetSetupMessage();
	string? GetQuality();
	AudioSettings GetAudioSettings();
	bool GetShuffle();

	void OnChanged(Action handler);
}
