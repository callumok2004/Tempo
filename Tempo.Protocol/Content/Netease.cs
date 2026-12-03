using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Content;

public static class Netease
{
	private const string Search = "https://music.163.com/api/search/get";
	private const string Lyric = "https://music.163.com/api/song/lyric";

	public static async Task<Lyrics?> GetAsync(HttpClient http, TrackInfo track, CancellationToken cancellation) {
		string artist = track.Artists.Length > 0 ? track.Artists[0] : string.Empty;
		string query = Uri.EscapeDataString($"{track.Name} {artist}");
		long? id = null;

		using (HttpRequestMessage request = Create($"{Search}?s={query}&type=1&limit=10&offset=0"))
		using (HttpResponseMessage response = await http.SendAsync(request, cancellation)) {
			if (!response.IsSuccessStatusCode) return null;

			using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellation));

			if (!document.RootElement.TryGetProperty("result", out JsonElement result) || !result.TryGetProperty("songs", out JsonElement songs)) return null;

			double bestDelta = double.MaxValue;

			foreach (JsonElement song in songs.EnumerateArray()) {
				double duration = song.TryGetProperty("duration", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() / 1000d : 0d;
				double delta = Math.Abs(duration - track.Duration.TotalSeconds);

				if (delta > 3d || delta >= bestDelta || !song.TryGetProperty("id", out JsonElement songId)) continue;

				bestDelta = delta;
				id = songId.GetInt64();
			}
		}

		if (id is not { } chosen) return null;

		using HttpRequestMessage lyricRequest = Create($"{Lyric}?id={chosen}&lv=-1&kv=-1&tv=-1");
		using HttpResponseMessage lyricResponse = await http.SendAsync(lyricRequest, cancellation);

		if (!lyricResponse.IsSuccessStatusCode) return null;

		using JsonDocument lyrics = JsonDocument.Parse(await lyricResponse.Content.ReadAsByteArrayAsync(cancellation));

		if (!lyrics.RootElement.TryGetProperty("lrc", out JsonElement lrc) || !lrc.TryGetProperty("lyric", out JsonElement text) || text.GetString() is not { Length: > 0 } content) return null;

		LyricLine[] lines = LrcLib.Parse(content);
		return lines.Length > 0 ? new Lyrics(true, lines, "Netease") : null;
	}

	private static HttpRequestMessage Create(string url) {
		HttpRequestMessage request = new(HttpMethod.Get, url);
		request.Headers.UserAgent.ParseAdd("Mozilla/5.0");
		request.Headers.Referrer = new Uri("https://music.163.com/");
		return request;
	}
}
