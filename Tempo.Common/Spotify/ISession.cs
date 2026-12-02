namespace Tempo.Common.Spotify;

public enum SessionState : byte
{
	Disconnected,
	Connecting,
	SigningIn,
	Connected,
	Failed,
}

public interface ISession
{
	void Start();
	void SignOut();

	SessionState GetState();
	string? GetUsername();
	string? GetCountry();
	string? GetError();

	void OnStateChanged(Action handler);
	void OnPacket(byte command, Action<byte[]> handler);

	Task<string> GetAccessTokenAsync(CancellationToken cancellation);

	Task SendAsync(byte command, ReadOnlyMemory<byte> payload, CancellationToken cancellation);
}
