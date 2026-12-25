using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Tempo.Protocol.Auth;

public static class OAuthFlow
{
	public const string ClientId = "65b708073fc0480ea92a077233ca87bd";

	private const int Port = 8898;
	private const string RedirectUri = "http://127.0.0.1:8898/login";
	private const string AuthorizeEndpoint = "https://accounts.spotify.com/authorize";
	private const string TokenEndpoint = "https://accounts.spotify.com/api/token";
	private const string Scopes = "app-remote-control playlist-modify playlist-modify-private playlist-modify-public playlist-read playlist-read-collaborative playlist-read-private streaming ugc-image-upload user-follow-modify user-follow-read user-library-modify user-library-read user-modify user-modify-playback-state user-modify-private user-personalized user-read-currently-playing user-read-email user-read-play-history user-read-playback-position user-read-playback-state user-read-private user-read-recently-played user-top-read";

	private const string DonePage = "<!doctype html><title>Tempo</title><body style=\"background:#060606;color:#fff;font-family:Segoe UI,sans-serif;display:grid;place-items:center;height:100vh;margin:0\"><p>Signed in. You can close this tab and go back to Tempo.</p></body>";

	public static Task<OAuthToken> RefreshAsync(HttpClient http, string refreshToken, CancellationToken cancellation) => RequestTokenAsync(http, [
		new("grant_type", "refresh_token"),
		new("refresh_token", refreshToken),
		new("client_id", ClientId),
	], refreshToken, cancellation);

	public static async Task<OAuthToken> SignInAsync(HttpClient http, CancellationToken cancellation) {
		string verifier = Base64Url(RandomNumberGenerator.GetBytes(64));
		string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
		string state = Base64Url(RandomNumberGenerator.GetBytes(16));

		using HttpListener listener = new();
		listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
		listener.Start();

		string url = $"{AuthorizeEndpoint}?response_type=code&client_id={ClientId}&redirect_uri={Uri.EscapeDataString(RedirectUri)}&code_challenge_method=S256&code_challenge={challenge}&state={state}&scope={Uri.EscapeDataString(Scopes)}";
		Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

		string code = await WaitForCodeAsync(listener, state, cancellation);

		return await RequestTokenAsync(http, [
			new("grant_type", "authorization_code"),
			new("code", code),
			new("redirect_uri", RedirectUri),
			new("client_id", ClientId),
			new("code_verifier", verifier),
		], null, cancellation);
	}

	private static async Task<OAuthToken> RequestTokenAsync(HttpClient http, KeyValuePair<string, string>[] fields, string? previousRefresh, CancellationToken cancellation) {
		using FormUrlEncodedContent form = new(fields);
		using HttpResponseMessage response = await http.PostAsync(TokenEndpoint, form, cancellation);
		response.EnsureSuccessStatusCode();

		await using Stream stream = await response.Content.ReadAsStreamAsync(cancellation);
		using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellation);
		JsonElement root = document.RootElement;

		string access = root.GetProperty("access_token").GetString() ?? throw new InvalidDataException("Token response had no access_token.");
		string? refresh = root.TryGetProperty("refresh_token", out JsonElement value) ? value.GetString() : previousRefresh;
		int lifetime = root.TryGetProperty("expires_in", out JsonElement expires) ? expires.GetInt32() : 3600;

		return new OAuthToken(access, refresh ?? throw new InvalidDataException("Token response had no refresh_token."), DateTimeOffset.UtcNow.AddSeconds(lifetime));
	}

	private static async Task<string> WaitForCodeAsync(HttpListener listener, string state, CancellationToken cancellation) {
		await using CancellationTokenRegistration registration = cancellation.Register(listener.Stop);

		while (true) {
			HttpListenerContext context;

			try {
				context = await listener.GetContextAsync();
			}
			catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException && cancellation.IsCancellationRequested) {
				throw new OperationCanceledException(cancellation);
			}

			if (context.Request.Url?.AbsolutePath != "/login") {
				context.Response.StatusCode = 404;
				context.Response.Close();
				continue;
			}

			string? code = context.Request.QueryString["code"];
			string? returned = context.Request.QueryString["state"];
			string? error = context.Request.QueryString["error"];

			byte[] page = Encoding.UTF8.GetBytes(DonePage);
			context.Response.ContentType = "text/html; charset=utf-8";
			await context.Response.OutputStream.WriteAsync(page, cancellation);
			context.Response.Close();

			if (error is not null) throw new InvalidOperationException($"Spotify sign-in failed: {error}.");

			if (code is not null && returned == state) return code;
		}
	}

	private static string Base64Url(ReadOnlySpan<byte> data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
