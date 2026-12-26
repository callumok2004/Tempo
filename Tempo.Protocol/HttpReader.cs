using System.Text;
using System.Text.Json;

namespace Tempo.Protocol;

public static class HttpReader
{
	private const int SnippetBytes = 300;
	private const int FirstBuffer = 4096;

	public static Task<JsonDocument> ReadJsonAsync(this HttpClient http, HttpRequestMessage request, CancellationToken cancellation) => ReadAsync(http, request, static (stream, token) => JsonDocument.ParseAsync(stream, cancellationToken: token), cancellation);

	public static Task<byte[]> ReadBytesAsync(this HttpClient http, HttpRequestMessage request, CancellationToken cancellation) => ReadAsync(http, request, ReadAllAsync, cancellation);

	private static async Task<T> ReadAsync<T>(HttpClient http, HttpRequestMessage request, Func<Stream, CancellationToken, Task<T>> read, CancellationToken cancellation) {
		using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
		timeout.CancelAfter(http.Timeout);
		using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

		try {
			await using Stream stream = await response.Content.ReadAsStreamAsync(timeout.Token);

			if (response.IsSuccessStatusCode) return await read(stream, timeout.Token);

			byte[] start = new byte[SnippetBytes];
			int length = await stream.ReadAtLeastAsync(start, start.Length, false, timeout.Token);
			throw new HttpRequestException($"HTTP {(int)response.StatusCode} {Encoding.UTF8.GetString(start, 0, length)}", null, response.StatusCode);
		}
		catch (IOException exception) {
			throw new HttpRequestException(exception.Message, exception);
		}
	}

	private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken cancellation) {
		byte[] buffer = new byte[FirstBuffer];
		int length = 0;

		while (true) {
			int read = await stream.ReadAsync(buffer.AsMemory(length), cancellation);

			if (read == 0) break;

			length += read;

			if (length == buffer.Length) Array.Resize(ref buffer, length * 2);
		}

		Array.Resize(ref buffer, length);
		return buffer;
	}
}
