using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public sealed class PathfinderClient(ISession session) : IDisposable
{
	private const string Endpoint = "https://api-partner.spotify.com/pathfinder/v2/query";

	private readonly HttpClient _http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });
	private QueryHashes? _hashes;

	private QueryHashes Hashes => _hashes ??= new QueryHashes(_http);

	public async Task<JsonDocument> QueryAsync(string operation, string variables, CancellationToken cancellation) {
		long started = System.Diagnostics.Stopwatch.GetTimestamp();

		for (int attempt = 0; ; attempt++) {
			string hash = await Hashes.GetAsync(operation, cancellation);
			string body = $"{{\"variables\":{variables},\"operationName\":\"{operation}\",\"extensions\":{{\"persistedQuery\":{{\"version\":1,\"sha256Hash\":\"{hash}\"}}}}}}";

			using HttpRequestMessage request = new(HttpMethod.Post, Endpoint);
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await session.GetAccessTokenAsync(cancellation));
			request.Headers.Add("app-platform", "WebPlayer");
			request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

			using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
			timeout.CancelAfter(_http.Timeout);
			using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

			if (attempt == 0 && response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound) {
				Tempo.Core.Log.Write($"Pathfinder {operation}: HTTP {(int)response.StatusCode}, refreshing query hashes");
				await Hashes.RefreshAsync(cancellation);
				continue;
			}

			response.EnsureSuccessStatusCode();

			JsonDocument document = await ParseAsync(response, timeout.Token);
			double elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;

			if (elapsed > 1500) Tempo.Core.Log.Write($"Pathfinder {operation}: slow ({elapsed:F0} ms)");

			if (document.RootElement.TryGetProperty("errors", out JsonElement errors)) {
				string text = errors.GetRawText();
				Tempo.Core.Log.Write($"Pathfinder {operation}: {text.AsSpan(0, Math.Min(text.Length, 300))}");
			}

			return document;
		}
	}

	private static async Task<JsonDocument> ParseAsync(HttpResponseMessage response, CancellationToken cancellation) {
		try {
			await using Stream stream = await response.Content.ReadAsStreamAsync(cancellation);
			return await JsonDocument.ParseAsync(stream, cancellationToken: cancellation);
		}
		catch (IOException exception) {
			throw new HttpRequestException(exception.Message, exception);
		}
	}

	public void Dispose() => _http.Dispose();
}
