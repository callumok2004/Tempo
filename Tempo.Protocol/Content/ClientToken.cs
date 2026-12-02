using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

using Tempo.Protocol.Auth;
using Tempo.Protocol.Protobuf;

namespace Tempo.Protocol.Content;

public sealed class ClientToken(HttpClient http)
{
	private const string Endpoint = "https://clienttoken.spotify.com/v1/clienttoken";
	private const string ClientVersion = "1.2.52.442";

	private readonly SemaphoreSlim _gate = new(1, 1);
	private string? _token;
	private DateTimeOffset _refreshAt;

	public async Task<string> GetAsync(CancellationToken cancellation) {
		if (_token is { } cached && DateTimeOffset.UtcNow < _refreshAt) return cached;

		await _gate.WaitAsync(cancellation);

		try {
			if (_token is { } fresh && DateTimeOffset.UtcNow < _refreshAt) return fresh;

			ProtoWriter windows = new ProtoWriter().Varint(1, 10).Varint(3, 21370).Varint(4, 2).Varint(5, 9).Varint(6, 9).Varint(7, 332).Varint(8, 34404).Varint(10, 1);
			ProtoWriter sdk = new ProtoWriter().Message(1, new ProtoWriter().Message(5, windows)).String(2, DeviceId());
			ProtoWriter request = new ProtoWriter().Varint(1, 1).Message(2, new ProtoWriter().String(1, ClientVersion).String(2, OAuthFlow.ClientId).Message(3, sdk));

			using HttpRequestMessage message = new(HttpMethod.Post, Endpoint) { Content = new ByteArrayContent(request.Written.ToArray()) };
			message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");
			message.Headers.Accept.ParseAdd("application/x-protobuf");

			using HttpResponseMessage response = await http.SendAsync(message, cancellation);
			response.EnsureSuccessStatusCode();

			byte[] payload = await response.Content.ReadAsByteArrayAsync(cancellation);
			(string token, int refreshAfter) = Parse(payload);

			_token = token;
			_refreshAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, refreshAfter));
			return token;
		}
		finally {
			_gate.Release();
		}
	}

	private static (string Token, int RefreshAfter) Parse(ReadOnlySpan<byte> payload) {
		ProtoReader reader = new(payload);

		while (reader.Next()) {
			if (reader.Field == 3) throw new InvalidOperationException("Spotify asked for a client-token challenge, which Tempo does not answer yet.");

			if (reader.Field != 2) continue;

			ProtoReader granted = reader.Message;
			string? token = null;
			int refreshAfter = 3600;

			while (granted.Next()) {
				if (granted.Field == 1) token = granted.String;
				else if (granted.Field == 3) refreshAfter = (int)granted.Varint;
			}

			if (token is not null) return (token, refreshAfter);
		}

		throw new InvalidDataException("Client-token response had no granted token.");
	}

	public static string DeviceId() => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes("tempo:" + Environment.MachineName)));
}
