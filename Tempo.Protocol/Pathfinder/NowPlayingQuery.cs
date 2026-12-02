using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class NowPlayingQuery
{
	public static async Task<NowPlayingInfo> FetchAsync(PathfinderClient client, string trackUri, string artistUri, CancellationToken cancellation) {
		string artist = JsonSerializer.Serialize(artistUri, PathfinderJson.Default.String);
		string track = JsonSerializer.Serialize(trackUri, PathfinderJson.Default.String);
		using JsonDocument document = await client.QueryAsync("queryNpvArtist", $"{{\"artistUri\":{artist},\"trackUri\":{track},\"contributorsLimit\":10,\"contributorsOffset\":0,\"enableRelatedVideos\":false,\"enableRelatedAudioTracks\":false}}", cancellation);

		JsonElement data = document.RootElement.GetProperty("data");
		List<Credit> credits = [];

		if (TryPath(data, out JsonElement contributors, "trackUnion", "creditsTrait", "contributors", "items")) {
			foreach (JsonElement contributor in contributors.EnumerateArray()) credits.Add(new Credit(Text(contributor, "name"), Text(contributor, "role"), Text(contributor, "uri") is { Length: > 0 } uri ? uri : null));
		}

		if (!TryPath(data, out JsonElement union, "artistUnion")) return new NowPlayingInfo(artistUri, string.Empty, null, null, 0, string.Empty, [.. credits]);

		string name = TryPath(union, out JsonElement profileName, "profile", "name") ? profileName.GetString() ?? string.Empty : string.Empty;
		string biography = TryPath(union, out JsonElement bio, "profile", "biography", "text") ? StripTags(bio.GetString() ?? string.Empty) : string.Empty;
		long listeners = TryPath(union, out JsonElement monthly, "stats", "monthlyListeners") && monthly.ValueKind == JsonValueKind.Number ? monthly.GetInt64() : 0;
		string? avatar = TryPath(union, out JsonElement avatarImage, "visuals", "avatarImage") ? Image(avatarImage) : null;
		string? header = TryPath(union, out JsonElement gallery, "visuals", "gallery", "items") && gallery.GetArrayLength() > 0 ? Image(gallery[0]) : TryPath(union, out JsonElement headerImage, "headerImage", "data") ? Image(headerImage) : avatar;

		return new NowPlayingInfo(artistUri, name, avatar, header, listeners, biography, [.. credits]);
	}

	private static string? Image(JsonElement image) {
		if (!image.TryGetProperty("sources", out JsonElement sources) || sources.ValueKind != JsonValueKind.Array || sources.GetArrayLength() == 0) return null;

		string? best = null;
		int bestWidth = -1;

		foreach (JsonElement source in sources.EnumerateArray()) {
			int width = source.TryGetProperty("width", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : 640;

			if (width > 800 || width <= bestWidth) continue;

			bestWidth = width;
			best = Text(source, "url");
		}

		return best ?? Text(sources[0], "url");
	}

	private static string StripTags(string text) {
		System.Text.StringBuilder builder = new(text.Length);
		bool inTag = false;

		foreach (char character in text) {
			if (character == '<') inTag = true;
			else if (character == '>') inTag = false;
			else if (!inTag) builder.Append(character);
		}

		return System.Net.WebUtility.HtmlDecode(builder.ToString());
	}

	private static bool TryPath(JsonElement element, out JsonElement result, params ReadOnlySpan<string> path) {
		result = element;

		foreach (string segment in path) {
			if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty(segment, out result) || result.ValueKind == JsonValueKind.Null) return false;
		}

		return true;
	}

	private static string Text(JsonElement element, string property) =>
		element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
}
