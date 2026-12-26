using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class NowPlayingQuery
{
	private const int MaxWidth = 800;
	private const int UnknownWidth = 640;

	public static async Task<NowPlayingInfo> FetchAsync(PathfinderClient client, string trackUri, string artistUri, CancellationToken cancellation) {
		string artist = JsonSerializer.Serialize(artistUri, PathfinderJson.Default.String);
		string track = JsonSerializer.Serialize(trackUri, PathfinderJson.Default.String);
		UnionReply reply = await client.QueryAsync("queryNpvArtist", $"{{\"artistUri\":{artist},\"trackUri\":{track},\"contributorsLimit\":10,\"contributorsOffset\":0,\"enableRelatedVideos\":false,\"enableRelatedAudioTracks\":false}}", PathfinderJson.Default.Union, cancellation) ?? throw new InvalidDataException("Spotify returned no artist details.");

		List<Credit> credits = [];

		foreach (Contributor? contributor in reply.TrackUnion?.CreditsTrait?.Contributors?.Items ?? []) {
			if (contributor is not null) credits.Add(new Credit(contributor.Name ?? string.Empty, contributor.Role ?? string.Empty, contributor.Uri is { Length: > 0 } uri ? uri : null));
		}

		if (reply.ArtistUnion is not { } union) return new NowPlayingInfo(artistUri, string.Empty, null, null, 0, string.Empty, [.. credits]);

		string? avatar = Image(union.Visuals?.AvatarImage);
		string? header = union.Visuals?.Gallery?.Items is [{ } first, ..] ? Image(first) : union.HeaderImage?.Data is { } banner ? Image(banner) : avatar;

		return new NowPlayingInfo(artistUri, union.Profile?.Name ?? string.Empty, avatar, header, union.Stats?.MonthlyListeners ?? 0, Html.Strip(union.Profile?.Biography?.Text), [.. credits]);
	}

	private static string? Image(Picture? picture) => picture?.Largest(MaxWidth, UnknownWidth);
}
