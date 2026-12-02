using System.Net.Http.Headers;
using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Protocol.Protobuf;

namespace Tempo.Protocol.Content;

public sealed class ContentService : IContent, IDisposable
{
	private const string SpClient = "https://spclient.wg.spotify.com";
	private const string ImageHost = "https://i.scdn.co/image/";
	private const int ImageLarge = 2;

	private readonly ISession _session;
	private readonly HttpClient _http = new();
	private readonly ClientToken _clientToken;

	public ContentService(ISession session) {
		_session = session;
		_clientToken = new ClientToken(_http);
	}

	public async Task<TrackInfo> GetTrackAsync(string uri, CancellationToken cancellation) {
		const int TrackV4 = 10;

		ProtoWriter body = new ProtoWriter().Message(2, new ProtoWriter().String(1, uri).Message(2, new ProtoWriter().Varint(1, TrackV4)));
		byte[] response = await SendAsync(HttpMethod.Post, $"{SpClient}/extended-metadata/v0/extended-metadata?market=from_token", body.Written.ToArray(), cancellation);
		return ParseTrack(uri, ExtensionData(response));
	}

	private async Task<byte[]> SendAsync(HttpMethod method, string url, byte[]? protobuf, CancellationToken cancellation) {
		using HttpRequestMessage request = new(method, url);
		request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await _session.GetAccessTokenAsync(cancellation));
		request.Headers.Add("client-token", await _clientToken.GetAsync(cancellation));

		if (protobuf is not null) {
			request.Content = new ByteArrayContent(protobuf);
			request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");
		}

		using HttpResponseMessage response = await _http.SendAsync(request, cancellation);
		response.EnsureSuccessStatusCode();
		return await response.Content.ReadAsByteArrayAsync(cancellation);
	}

	private static byte[] ExtensionData(ReadOnlySpan<byte> response) {
		ProtoReader batch = new(response);

		while (batch.Find(2)) {
			ProtoReader array = batch.Message;

			while (array.Find(3)) {
				ProtoReader data = array.Message;

				while (data.Find(3)) {
					ProtoReader any = data.Message;

					if (any.Find(2)) return any.Bytes.ToArray();
				}
			}
		}

		throw new InvalidDataException("Extended metadata response had no track data.");
	}

	private static TrackInfo ParseTrack(string uri, ReadOnlySpan<byte> payload) {
		ProtoReader reader = new(payload);
		byte[] gid = [];
		string name = string.Empty;
		string album = string.Empty;
		string? cover = null;
		List<string> artists = [];
		List<AudioFile> files = [];
		List<AudioFile> alternativeFiles = [];
		int duration = 0;

		while (reader.Next()) {
			switch (reader.Field) {
				case 1: gid = reader.Bytes.ToArray(); break;
				case 2: name = reader.String; break;
				case 3: ParseAlbum(reader.Message, ref album, ref cover); break;
				case 4: artists.Add(NameOf(reader.Message)); break;
				case 7: duration = (int)((reader.Varint >> 1) ^ (~(reader.Varint & 1) + 1)); break;
				case 12: files.Add(ParseFile(reader.Message)); break;
				case 13: if (alternativeFiles.Count == 0) CollectFiles(reader.Message, alternativeFiles); break;
			}
		}

		if (files.Count == 0) files = alternativeFiles;

		return new TrackInfo(uri, gid, name, album, [.. artists], TimeSpan.FromMilliseconds(duration), cover, [.. files]);
	}

	private static void ParseAlbum(ProtoReader reader, ref string album, ref string? cover) {
		while (reader.Next()) {
			if (reader.Field == 2) album = reader.String;
			else if (reader.Field == 17) cover = ParseImageGroup(reader.Message);
		}
	}

	private static string? ParseImageGroup(ProtoReader reader) {
		string? fallback = null;

		while (reader.Next()) {
			if (reader.Field != 1) continue;

			ProtoReader image = reader.Message;
			byte[]? fileId = null;
			int size = 0;

			while (image.Next()) {
				if (image.Field == 1) fileId = image.Bytes.ToArray();
				else if (image.Field == 2) size = (int)image.Varint;
			}

			if (fileId is null) continue;

			string url = ImageHost + Convert.ToHexStringLower(fileId);

			if (size == ImageLarge) return url;

			fallback ??= url;
		}

		return fallback;
	}

	private static string NameOf(ProtoReader reader) => reader.Find(2) ? reader.String : string.Empty;

	private static AudioFile ParseFile(ProtoReader reader) {
		byte[] fileId = [];
		AudioFormat format = AudioFormat.OggVorbis96;

		while (reader.Next()) {
			if (reader.Field == 1) fileId = reader.Bytes.ToArray();
			else if (reader.Field == 2) format = (AudioFormat)reader.Varint;
		}

		return new AudioFile(fileId, format);
	}

	private static void CollectFiles(ProtoReader reader, List<AudioFile> files) {
		while (reader.Next()) {
			if (reader.Field == 12) files.Add(ParseFile(reader.Message));
		}
	}

	public void Dispose() => _http.Dispose();
}
