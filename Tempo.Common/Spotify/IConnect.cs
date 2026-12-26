namespace Tempo.Common.Spotify;

public sealed record ConnectDevice(string Id, string Name, string Type, bool Active);

public interface IConnect
{
	const string LocalDeviceName = "Tempo";

	void Attach();
	Task<ConnectDevice[]> GetDevicesAsync(CancellationToken cancellation);
	Task<bool> TransferAsync(string deviceId, CancellationToken cancellation);
	Task<bool> ExtendAsync(string deviceName, string contextUri, IReadOnlyList<string> trackUris, CancellationToken cancellation);
	Task<bool> PlayAsync(string deviceName, string contextUri, string? contextUrl, IReadOnlyList<string> trackUris, string trackUri, string origin, CancellationToken cancellation);

	PlayerQueue Queue { get; }
	void OnQueueChanged(Action handler);
	Task<bool> SkipToAsync(string deviceName, string uid, string uri, CancellationToken cancellation);
	Task<bool> SetQueueAsync(string deviceName, Func<QueueTrack[], QueueTrack[]?> edit, CancellationToken cancellation);

	JamStatus Jam { get; }
	void OnJamChanged(Action handler);
	void OnLibraryChanged(Action handler);
	void OnPlaybackSettingsChanged(Action handler);
	Task<JamStatus> RefreshJamAsync(CancellationToken cancellation);
	Task<bool> StartJamAsync(CancellationToken cancellation);
	Task<bool> JoinJamAsync(string link, CancellationToken cancellation);
	Task<bool> LeaveJamAsync(CancellationToken cancellation);
	Task<bool> EndJamAsync(CancellationToken cancellation);
	Task<bool> KickJamMemberAsync(string memberId, CancellationToken cancellation);
	Task<bool> KickAllJamMembersAsync(CancellationToken cancellation);
	Task<bool> SetJamQueueOnlyAsync(bool enabled, CancellationToken cancellation);
	Task<bool> SetJamVolumeControlAsync(bool enabled, CancellationToken cancellation);
	Task<bool> AcceptJamRequestAsync(string username, CancellationToken cancellation);
	Task<bool> RejectJamRequestAsync(string username, CancellationToken cancellation);
	Task<bool> RejectAllJamRequestsAsync(CancellationToken cancellation);
	Task<bool> RequestJamUpgradeAsync(CancellationToken cancellation);
	Task<bool> SendJamCommandAsync(string endpoint, Action<System.Text.Json.Utf8JsonWriter>? fields, CancellationToken cancellation);
}
