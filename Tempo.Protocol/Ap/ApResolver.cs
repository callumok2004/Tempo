using System.Text.Json;

namespace Tempo.Protocol.Ap;

public static class ApResolver
{
	private const string Endpoint = "https://apresolve.spotify.com/?type=accesspoint";

	private static readonly (string Host, int Port) Fallback = ("ap.spotify.com", 4070);

	public static async Task<List<(string Host, int Port)>> ResolveAsync(HttpClient http, CancellationToken cancellation) {
		List<(string Host, int Port)> results = [];

		try {
			await using Stream stream = await http.GetStreamAsync(Endpoint, cancellation);
			using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellation);

			if (document.RootElement.TryGetProperty("accesspoint", out JsonElement points)) {
				foreach (JsonElement point in points.EnumerateArray()) {
					if (point.GetString() is { } address && Parse(address) is { } parsed) results.Add(parsed);
				}
			}
		}
		catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException) {
		}

		if (results.Count == 0) results.Add(Fallback);

		return results;
	}

	private static (string Host, int Port)? Parse(ReadOnlySpan<char> address) {
		int colon = address.LastIndexOf(':');

		if (colon <= 0 || !int.TryParse(address[(colon + 1)..], out int port)) return null;

		return (address[..colon].ToString(), port);
	}
}
