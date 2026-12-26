using System.Globalization;
using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class TrackQuery
{
	public static async Task<TrackPage> FetchAsync(PathfinderClient client, string uri, CancellationToken cancellation) {
		string term = JsonSerializer.Serialize(uri, PathfinderJson.Default.String);
		UnionReply? reply = await client.QueryAsync("getTrack", $"{{\"uri\":{term}}}", PathfinderJson.Default.Union, cancellation);

		if (reply?.TrackUnion is not { Name.Length: > 0 } track) throw new InvalidDataException("Song not found.");

		List<string> uris = [];
		List<string> names = [];
		string? artistImage = null;

		foreach (Listing<ArtistRef>? group in (ReadOnlySpan<Listing<ArtistRef>?>)[track.FirstArtist, track.OtherArtists]) {
			foreach (ArtistRef? artist in group?.Items ?? []) {
				if (artist is null) continue;

				uris.Add(artist.Uri ?? string.Empty);
				names.Add(artist.Profile?.Name ?? string.Empty);
				artistImage ??= artist.Visuals?.AvatarImage?.Smallest(150);
			}
		}

		AlbumRef? album = track.AlbumOfTrack;
		string? cover = album?.CoverArt?.Largest();
		string year = album?.Date is not { } date ? string.Empty : date.IsoString is { Length: >= 4 } iso ? iso[..4] : date.Year?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

		Entity entity = new(EntityKind.Track, uri, track.Name, string.Join(", ", names), cover, Length.Of(track.Duration), album?.Name) { ArtistUris = [.. uris], ArtistNames = [.. names], AlbumUri = album?.Uri };
		return new TrackPage(entity, cover, year, track.Playcount ?? 0, track.ContentRating?.Label == "EXPLICIT", album?.Name, artistImage);
	}
}
