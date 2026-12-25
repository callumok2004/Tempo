using System.Globalization;
using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;

namespace Tempo.Protocol.Content;

public static class LrcLib
{
	private const string Endpoint = "https://lrclib.net/api/get";

	public static async Task<Lyrics?> GetAsync(HttpClient http, TrackInfo track, CancellationToken cancellation) {
		string artist = track.Artists.Length > 0 ? track.Artists[0] : string.Empty;
		string url = $"{Endpoint}?track_name={Uri.EscapeDataString(track.Name)}&artist_name={Uri.EscapeDataString(artist)}&album_name={Uri.EscapeDataString(track.Album)}&duration={(int)Math.Round(track.Duration.TotalSeconds)}";
		using HttpRequestMessage request = new(HttpMethod.Get, url);
		request.Headers.UserAgent.ParseAdd("Tempo/1.0");
		using HttpResponseMessage response = await http.SendAsync(request, cancellation);

		if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;

		if (!response.IsSuccessStatusCode) {
			Log.Write($"LRCLIB: HTTP {(int)response.StatusCode}");
			return null;
		}

		using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellation));
		JsonElement root = document.RootElement;

		if (root.TryGetProperty("syncedLyrics", out JsonElement synced) && synced.GetString() is { Length: > 0 } lrc) return new Lyrics(true, Parse(lrc), "LRCLIB");

		if (root.TryGetProperty("plainLyrics", out JsonElement plain) && plain.GetString() is { Length: > 0 } text) return new Lyrics(false, [.. text.Split('\n').Select(static line => new LyricLine(TimeSpan.Zero, line.TrimEnd('\r')))], "LRCLIB");

		return null;
	}

	public static async Task<Lyrics?> SearchAsync(HttpClient http, TrackInfo track, CancellationToken cancellation) {
		string artist = track.Artists.Length > 0 ? track.Artists[0] : string.Empty;
		using HttpRequestMessage request = new(HttpMethod.Get, $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(track.Name)}&artist_name={Uri.EscapeDataString(artist)}");
		request.Headers.UserAgent.ParseAdd("Tempo/1.0");
		using HttpResponseMessage response = await http.SendAsync(request, cancellation);

		if (!response.IsSuccessStatusCode) return null;

		using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellation));
		JsonElement? best = null;
		double bestDelta = double.MaxValue;

		foreach (JsonElement item in document.RootElement.EnumerateArray()) {
			double duration = item.TryGetProperty("duration", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0d;
			double delta = Math.Abs(duration - track.Duration.TotalSeconds);
			bool hasSynced = item.TryGetProperty("syncedLyrics", out JsonElement synced) && synced.ValueKind == JsonValueKind.String;

			if (delta > 5d) continue;

			if (hasSynced) delta -= 10d;

			if (delta >= bestDelta) continue;

			bestDelta = delta;
			best = item;
		}

		if (best is not { } chosen) return null;

		if (chosen.TryGetProperty("syncedLyrics", out JsonElement lrc) && lrc.GetString() is { Length: > 0 } text) return new Lyrics(true, Parse(text), "LRCLIB");

		if (chosen.TryGetProperty("plainLyrics", out JsonElement plain) && plain.GetString() is { Length: > 0 } words) return new Lyrics(false, [.. words.Split('\n').Select(static line => new LyricLine(TimeSpan.Zero, line.TrimEnd('\r')))], "LRCLIB");

		return null;
	}

	public static LyricLine[] Parse(string lrc) {
		List<LyricLine> lines = [];
		List<TimeSpan> starts = [];

		foreach (string raw in lrc.Split('\n')) {
			ReadOnlySpan<char> line = raw.AsSpan().Trim();
			starts.Clear();

			while (line.Length > 0 && line[0] == '[') {
				int close = line.IndexOf(']');

				if (close < 0 || !TimeSpan.TryParseExact(line[1..close], [@"mm\:ss\.ff", @"mm\:ss\.fff", @"mm\:ss"], CultureInfo.InvariantCulture, out TimeSpan start)) break;

				starts.Add(start);
				line = line[(close + 1)..].TrimStart();
			}

			if (starts.Count == 0) continue;

			string words = line.ToString();

			foreach (TimeSpan start in starts) lines.Add(new LyricLine(start, words));
		}

		return [.. lines.OrderBy(static line => line.Start)];
	}
}
