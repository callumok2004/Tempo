using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public sealed class PathfinderClient(ISession session) : IDisposable
{
	private const string Endpoint = "https://api-partner.spotify.com/pathfinder/v2/query";

	private readonly HttpClient _http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });
	private QueryHashes? _hashes;

	private QueryHashes Hashes => _hashes ??= new QueryHashes(_http);

	public async Task<JsonDocument> QueryAsync(string operation, string variables, CancellationToken cancellation) {
		JsonDocument document = await SendAsync(operation, variables, static (stream, token) => new ValueTask<JsonDocument>(JsonDocument.ParseAsync(stream, cancellationToken: token)), cancellation);
		Report(operation, document.RootElement.TryGetProperty("errors", out JsonElement errors) ? errors : null);
		return document;
	}

	public async Task<T?> QueryAsync<T>(string operation, string variables, JsonTypeInfo<Reply<T>> type, CancellationToken cancellation) where T : class {
		Reply<T>? reply = await SendAsync(operation, variables, (stream, token) => JsonSerializer.DeserializeAsync(stream, type, token), cancellation);
		Report(operation, reply?.Errors);
		return reply?.Data;
	}

	private static void Report(string operation, JsonElement? errors) {
		if (errors is not { ValueKind: not JsonValueKind.Null } present) return;

		string text = present.GetRawText();
		Tempo.Core.Log.Write($"Pathfinder {operation}: {text.AsSpan(0, Math.Min(text.Length, 300))}");
	}

	private async Task<T> SendAsync<T>(string operation, string variables, Func<Stream, CancellationToken, ValueTask<T>> read, CancellationToken cancellation) {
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

			T result;

			try {
				await using Stream stream = await response.Content.ReadAsStreamAsync(timeout.Token);
				result = await read(stream, timeout.Token);
			}
			catch (IOException exception) {
				throw new HttpRequestException(exception.Message, exception);
			}

			double elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;

			if (elapsed > 1500) Tempo.Core.Log.Write($"Pathfinder {operation}: slow ({elapsed:F0} ms)");

			return result;
		}
	}

	public void Dispose() => _http.Dispose();
}
