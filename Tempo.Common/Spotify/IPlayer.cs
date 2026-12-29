namespace Tempo.Common.Spotify;

public enum PlaybackState : byte
{
	Stopped,
	Loading,
	Playing,
	Paused,
}

public enum RepeatMode : byte
{
	Off,
	Context,
	Track
}

public enum PlayerChange : byte
{
	Playback,
	Position,
	Volume,
}

public interface IPlayer
{
	void Play(string uri);
	void PlayContext(string contextUri, string trackUri, IReadOnlyList<string> trackUris);
	void TogglePause();
	void Next();
	void Previous();
	void Jump();
	void SetShuffle(bool enabled);
	void SetRepeat(RepeatMode mode);
	void Stop();
	void Seek(TimeSpan position);
	void SetVolume(float volume);
	void SetAudioSettings(AudioSettings settings);
	void RefreshAudioSettings();
	bool HasKey();
	void SetKey(string key);

	PlaybackState GetState();
	TrackInfo? GetTrack();
	string? GetContextUri();
	TrackInfo[] GetPreviousTracks();
	TrackInfo[] GetUpcomingTracks();
	QueueItem[] GetQueue();
	string? GetContextDescription();
	bool IsAutoplaying();
	bool IsDj();
	bool CanJump();
	void AddToQueue(string uri);
	void SkipTo(string uid, string uri);
	void RemoveFromQueue(string uid);
	void ClearQueue();
	void MoveInQueue(string uid, string targetUid, bool after);
	TimeSpan GetPosition();
	float GetVolume();
	string? GetError();
	string? GetSetupMessage();
	string? GetQuality();
	AudioSettings GetAudioSettings();
	bool GetShuffle();
	RepeatMode GetRepeat();

	void OnChanged(Action<PlayerChange> handler);
}
