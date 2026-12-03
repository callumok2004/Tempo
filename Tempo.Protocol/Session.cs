using System.Security.Cryptography;
using System.Text;

using Tempo.Common.Spotify;
using Tempo.Core;
using Tempo.Protocol.Ap;
using Tempo.Protocol.Auth;
using Tempo.Protocol.Protobuf;

namespace Tempo.Protocol;

public sealed class Session : ISession, IDisposable
{
	private const int AuthToken = 3;
	private const int CpuX86_64 = 2;
	private const int OsWindows = 1;

	private static readonly byte[] PongPayload = [0, 0, 0, 0];

	private readonly HttpClient _http = new();
	private readonly List<Action> _stateHandlers = [];
	private readonly Dictionary<byte, Action<byte[]>> _packetHandlers = [];
	private readonly Lock _gate = new();

	private CancellationTokenSource? _cancellation;
	private ApConnection? _connection;
	private SessionState _state;
	private string? _username;
	private string? _country;
	private string? _error;
	private int _lastAuthError;
	private OAuthToken? _token;

	public void Start() {
		lock (_gate) {
			if (_cancellation is not null) return;

			_cancellation = new CancellationTokenSource();
		}

		_ = RunAsync(_cancellation.Token);
	}

	public void SignOut() {
		StoredCredentials.Clear();
		Stop();
		_username = null;
		SetState(SessionState.Disconnected);
	}

	public SessionState GetState() => _state;

	public string? GetUsername() => _username;

	public string? GetCountry() => _country;

	public string? GetError() => _error;

	public void OnStateChanged(Action handler) {
		lock (_gate) _stateHandlers.Add(handler);
	}

	public void OnPacket(byte command, Action<byte[]> handler) {
		lock (_gate) _packetHandlers[command] = handler;
	}

	public Task SendAsync(byte command, ReadOnlyMemory<byte> payload, CancellationToken cancellation) =>
		_connection is { } connection ? connection.SendAsync(command, payload, cancellation) : throw new InvalidOperationException("Session is not connected.");

	private async Task RunAsync(CancellationToken cancellation) {
		try {
			for (int retry = 0; ; retry++) {
				bool connected = false;

				try {
					SetState(SessionState.Connecting);

					ApConnection connection = await ConnectAsync(cancellation);
					_connection = connection;

					SetState(SessionState.SigningIn);

					OAuthToken token = await AcquireTokenAsync(cancellation);

					if (!await LoginAsync(connection, AuthToken, Encoding.UTF8.GetBytes(token.AccessToken), cancellation)) throw new InvalidOperationException(_error ?? "Spotify rejected the sign-in.");

					_error = null;
					connected = true;
					retry = 0;
					SetState(SessionState.Connected);

					await ReceiveLoopAsync(connection, cancellation);
				}
				catch (Exception exception) when (exception is IOException or System.Net.Sockets.SocketException && !cancellation.IsCancellationRequested && retry < 5) {
					Log.Write($"Session connection dropped{(connected ? "" : " while connecting")}: {exception.Message}; reconnecting");
					if (_connection is { } dropped) await dropped.DisposeAsync();

					_connection = null;
					await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 1 << retry)), cancellation);
				}
			}
		}
		catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
		}
		catch (Exception exception) {
			Log.Write($"Session failed: {exception}");
			_error = exception.Message;
			SetState(SessionState.Failed);
		}
		finally {
			lock (_gate) {
				_cancellation?.Dispose();
				_cancellation = null;
			}
		}
	}

	private async Task<OAuthToken> AcquireTokenAsync(CancellationToken cancellation) {
		for (int attempt = 0; attempt < 2; attempt++) {
			if (StoredCredentials.LoadRefreshToken() is not { } refresh) break;

			try {
				return Remember(await OAuthFlow.RefreshAsync(_http, refresh, cancellation));
			}
			catch (HttpRequestException exception) {
				Log.Write($"Token refresh failed: {exception.Message}");
				await Task.Delay(500, cancellation);
			}
		}

		return Remember(await OAuthFlow.SignInAsync(_http, cancellation));
	}

	private readonly SemaphoreSlim _refresh = new(1, 1);

	public async Task<string> GetAccessTokenAsync(CancellationToken cancellation) {
		if (_token is { } token && token.Expires > DateTimeOffset.UtcNow.AddMinutes(1)) return token.AccessToken;

		await _refresh.WaitAsync(cancellation);

		try {
			if (_token is { } fresh && fresh.Expires > DateTimeOffset.UtcNow.AddMinutes(1)) return fresh.AccessToken;

			return (await AcquireTokenAsync(cancellation)).AccessToken;
		}
		finally {
			_refresh.Release();
		}
	}

	private OAuthToken Remember(OAuthToken token) {
		_token = token;
		StoredCredentials.SaveRefreshToken(token.RefreshToken);
		return token;
	}

	private async Task<ApConnection> ConnectAsync(CancellationToken cancellation) {
		Exception? last = null;

		foreach ((string host, int port) in await ApResolver.ResolveAsync(_http, cancellation)) {
			try {
				return await ApConnection.ConnectAsync(host, port, cancellation);
			}
			catch (Exception exception) when (exception is not OperationCanceledException) {
				last = exception;
			}
		}

		throw new InvalidOperationException($"Could not reach a Spotify access point: {last?.Message}");
	}

	private async Task<bool> LoginAsync(ApConnection connection, int type, byte[] data, CancellationToken cancellation) {
		ProtoWriter credentials = new ProtoWriter().Varint(20, (ulong)type).Bytes(30, data);

		ProtoWriter system = new ProtoWriter().Varint(10, CpuX86_64).Varint(60, OsWindows).String(90, "Tempo").String(100, DeviceId());

		ProtoWriter login = new ProtoWriter().Message(10, credentials).Message(50, system).String(70, "Tempo 0.1");

		await connection.SendAsync(PacketType.Login, login.Written.ToArray(), cancellation);

		while (true) {
			(byte command, byte[] payload) = await connection.ReceiveAsync(cancellation);

			if (command == PacketType.ApWelcome) {
				Welcome(payload);
				return true;
			}

			if (command == PacketType.AuthFailure) {
				ProtoReader failure = new(payload);
				_lastAuthError = failure.Find(10) ? (int)failure.Varint : -1;
				_error = $"Spotify refused sign-in (error {_lastAuthError}).";
				return false;
			}
		}
	}

	private void Welcome(ReadOnlySpan<byte> payload) {
		ProtoReader reader = new(payload);

		if (reader.Find(10)) _username = reader.String;
	}

	private async Task ReceiveLoopAsync(ApConnection connection, CancellationToken cancellation) {
		while (!cancellation.IsCancellationRequested) {
			(byte command, byte[] payload) = await connection.ReceiveAsync(cancellation);

			switch (command) {
				case PacketType.Ping:
					await connection.SendAsync(PacketType.Pong, PongPayload, cancellation);
					continue;
				case PacketType.CountryCode:
					_country = Encoding.ASCII.GetString(payload);
					continue;
			}

			Action<byte[]>? handler;

			lock (_gate) _packetHandlers.TryGetValue(command, out handler);

			handler?.Invoke(payload);
		}
	}

	private static string DeviceId() => Content.ClientToken.DeviceId();

	private void SetState(SessionState state) {
		_state = state;

		Action[] handlers;

		lock (_gate) handlers = [.. _stateHandlers];

		foreach (Action handler in handlers) handler();
	}

	private void Stop() {
		lock (_gate) _cancellation?.Cancel();

		_connection?.DisposeAsync();
		_connection = null;
	}

	public void Dispose() {
		Stop();
		_http.Dispose();
	}
}
