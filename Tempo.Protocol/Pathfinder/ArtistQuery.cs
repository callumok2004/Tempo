using System.Globalization;
using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class ArtistQuery
{
	private const int CardWidth = 250;

	public static async Task<ArtistPage> FetchAsync(PathfinderClient client, string uri, CancellationToken cancellation) {
		string term = JsonSerializer.Serialize(uri, PathfinderJson.Default.String);
		UnionReply? reply = await client.QueryAsync("queryArtistOverview", $"{{\"uri\":{term},\"locale\":\"\",\"preReleaseV2\":false,\"includeMusicVideoPreviews\":false}}", PathfinderJson.Default.Union, cancellation);

		if (reply?.ArtistUnion is not { } artist) throw new InvalidDataException("Artist not found.");

		string? header = (artist.HeaderImage?.Data ?? artist.Visuals?.HeaderImage)?.Largest();
		List<ArtistTrack> top = [];

		foreach (TrackEntry? entry in artist.Discography?.TopTracks?.Items ?? []) {
			if (Track(entry?.Track) is { } track) top.Add(track);
		}

		return new ArtistPage(uri, artist.Profile?.Name ?? string.Empty, artist.Profile?.Verified == true, artist.Stats?.MonthlyListeners ?? 0, artist.Stats?.Followers ?? 0, header, artist.Visuals?.AvatarImage?.Largest(), artist.Profile?.Biography?.Text, [.. top], Popular(artist.Discography), Releases(artist.Discography?.Albums), Releases(artist.Discography?.Singles), Releases(artist.Discography?.Compilations), Artists(artist.RelatedContent?.RelatedArtists), Releases(artist.RelatedContent?.AppearsOn), SearchQuery.Collect(artist.RelatedContent?.DiscoveredOnV2));
	}

	private static ArtistTrack? Track(Item? track) {
		if (track?.Uri is not { Length: > 0 } uri) return null;

		(string[] artistUris, string[] artistNames) = ArtistRefs.Read(track.Artists);
		Entity entity = new(EntityKind.Track, uri, track.Name ?? string.Empty, string.Join(", ", artistNames), track.AlbumOfTrack?.CoverArt?.Smallest(0), Length.Of(track.Duration), track.AlbumOfTrack?.Name ?? string.Empty) { ArtistUris = artistUris, ArtistNames = artistNames, AlbumUri = track.AlbumOfTrack?.Uri };
		return new ArtistTrack(entity, track.Playcount ?? 0, track.ContentRating?.Label == "EXPLICIT");
	}

	private static Entity[] Releases(Listing<Item>? listing) {
		List<Entity> releases = [];

		foreach (Item? item in listing?.Items ?? []) {
			if (Album(item?.Releases?.Items is [{ } first, ..] ? first : item) is { } entity) releases.Add(entity);
		}

		return [.. releases];
	}

	private static Entity[] Popular(Discography? discography) {
		Entity[] popular = Releases(discography?.PopularReleasesAlbums);

		return Album(discography?.Latest) is { } newest ? [newest, .. popular.Where(entity => entity.Uri != newest.Uri)] : popular;
	}

	private static Entity? Album(Item? album) {
		if (album?.Uri is not { Length: > 0 } uri) return null;

		string year = album.Date?.Year?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
		string type = album.Type switch {
			"SINGLE" => "Single",
			"EP" => "EP",
			"COMPILATION" => "Compilation",
			"ALBUM" => "Album",
			_ => string.Empty,
		};
		string subtitle = year.Length > 0 && type.Length > 0 ? $"{year} • {type}" : year + type;
		return new Entity(EntityKind.Album, uri, album.Name ?? string.Empty, subtitle, album.CoverArt?.Smallest(CardWidth), TimeSpan.Zero);
	}

	private static Entity[] Artists(Listing<ArtistRef>? related) {
		List<Entity> artists = [];

		foreach (ArtistRef? artist in related?.Items ?? []) {
			if (artist?.Uri is { Length: > 0 } uri) artists.Add(new Entity(EntityKind.Artist, uri, artist.Profile?.Name ?? string.Empty, "Artist", artist.Visuals?.AvatarImage?.Smallest(CardWidth), TimeSpan.Zero));
		}

		return [.. artists];
	}
}
