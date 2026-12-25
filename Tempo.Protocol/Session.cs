using System.Net;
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
	private const int TryAnotherAccessPoint = 2;
	private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(5);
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
	private Task<OAuthToken>? _acquiring;
	private bool _signedOut;

	public void Start() {
		CancellationTokenSource cancellation = new();

		lock (_gate) {
			if (_cancellation is not null) return;

			_cancellation = cancellation;
			_signedOut = false;
		}

		_ = RunAsync(cancellation);
	}

	public void SignOut() {
		lock (_gate) {
			_signedOut = true;
			_token = null;
			StoredCredentials.Clear();
		}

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

	private async Task RunAsync(CancellationTokenSource source) {
		CancellationToken cancellation = source.Token;

		try {
			for (int retry = 0; ; retry++) {
				bool connected = false;
				ApConnection? connection = null;

				try {
					SetState(SessionState.Connecting);

					connection = await ConnectAsync(cancellation);
					_connection = connection;

					SetState(SessionState.SigningIn);

					OAuthToken token = await AcquireAsync().WaitAsync(cancellation);

					if (!await LoginAsync(connection, AuthToken, Encoding.UTF8.GetBytes(token.AccessToken), cancellation)) {
						if (_lastAuthError == TryAnotherAccessPoint) throw new IOException(_error);

						throw new InvalidOperationException(_error ?? "Spotify rejected the sign-in.");
					}

					_error = null;
					connected = true;
					retry = 0;
					SetState(SessionState.Connected);

					await ReceiveLoopAsync(connection, cancellation);
				}
				catch (Exception exception) when (exception is IOException or System.Net.Sockets.SocketException or HttpRequestException or TimeoutException or OperationCanceledException && !cancellation.IsCancellationRequested) {
					Log.Write($"Session connection dropped{(connected ? "" : " while connecting")}: {exception.Message}; reconnecting");
				}
				finally {
					if (connection is not null) {
						Interlocked.CompareExchange(ref _connection, null, connection);
						await connection.DisposeAsync();
					}
				}

				await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 1 << Math.Min(retry, 5))), cancellation);
			}
		}
		catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
		}
		catch (Exception exception) when (cancellation.IsCancellationRequested) {
			Log.Write($"Session stopped: {exception.Message}");
		}
		catch (Exception exception) {
			Log.Write($"Session failed: {exception}");
			_error = exception.Message;

			lock (_gate) {
				if (ReferenceEquals(_cancellation, source)) _cancellation = null;
			}

			SetState(SessionState.Failed);
		}
	}

	private Task<OAuthToken> AcquireAsync() {
		lock (_gate) {
			if (_signedOut) return Task.FromException<OAuthToken>(new HttpRequestException("Not signed in to Spotify."));

			if (_token is { } token && IsFresh(token)) return Task.FromResult(token);

			if (_acquiring is { IsCompleted: false } running) return running;

			bool interactive = _cancellation is not null;
			CancellationToken cancellation = _cancellation?.Token ?? CancellationToken.None;
			return _acquiring = Task.Run(() => AcquireTokenAsync(interactive, cancellation));
		}
	}

	private async Task<OAuthToken> AcquireTokenAsync(bool interactive, CancellationToken cancellation) {
		for (int attempt = 0; attempt < 2; attempt++) {
			if (StoredCredentials.LoadRefreshToken() is not { } refresh) break;

			try {
				return Remember(await OAuthFlow.RefreshAsync(_http, refresh, CancellationToken.None));
			}
			catch (HttpRequestException exception) when (exception.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized) {
				Log.Write($"Token refresh failed: {exception.Message}");
				await Task.Delay(500, cancellation);
			}
		}

		if (!interactive) throw new HttpRequestException("Not signed in to Spotify.");

		return Remember(await OAuthFlow.SignInAsync(_http, cancellation));
	}

	private static bool IsFresh(OAuthToken token) => token.Expires > DateTimeOffset.UtcNow.AddMinutes(1);

	public async Task<string> GetAccessTokenAsync(CancellationToken cancellation) => _token is { } token && IsFresh(token) ? token.AccessToken : (await AcquireAsync().WaitAsync(cancellation)).AccessToken;

	private OAuthToken Remember(OAuthToken token) {
		lock (_gate) {
			if (_signedOut) throw new HttpRequestException("Not signed in to Spotify.");

			_token = token;
			StoredCredentials.SaveRefreshToken(token.RefreshToken);
			return token;
		}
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

		throw new IOException($"Could not reach a Spotify access point: {last?.Message}");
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
			(byte command, byte[] payload) = await connection.ReceiveAsync(cancellation).WaitAsync(IdleTimeout, cancellation);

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
		CancellationTokenSource? cancellation;

		lock (_gate) {
			cancellation = _cancellation;
			_cancellation = null;
		}

		cancellation?.Cancel();
	}

	public void Dispose() {
		Stop();
		_http.Dispose();
	}
}
