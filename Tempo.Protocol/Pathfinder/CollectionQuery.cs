using System.Globalization;
using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class CollectionQuery
{
	private const int ThumbnailWidth = 60;
	private const string LikedCover = "https://misc.scdn.co/liked-songs/liked-songs-300.png";

	public static Task<Collection> FetchAsync(PathfinderClient client, string uri, int offset, int limit, CancellationToken cancellation) {
		if (uri.StartsWith("spotify:album:", StringComparison.Ordinal)) return AlbumAsync(client, uri, offset, limit, cancellation);

		if (uri.StartsWith("spotify:collection", StringComparison.Ordinal) || uri.Contains(":collection", StringComparison.Ordinal)) return LikedSongsAsync(client, uri, offset, limit, cancellation);

		return PlaylistAsync(client, uri, offset, limit, cancellation);
	}

	private static async Task<Collection> PlaylistAsync(PathfinderClient client, string uri, int offset, int limit, CancellationToken cancellation) {
		string quoted = JsonSerializer.Serialize(uri, PathfinderJson.Default.String);
		CollectionReply? reply = await client.QueryAsync("fetchPlaylist", $"{{\"uri\":{quoted},\"offset\":{offset},\"limit\":{limit},\"enableWatchFeedEntrypoint\":false,\"includeEpisodeContentRatingsV2\":false}}", PathfinderJson.Default.Collection, cancellation);

		if (reply?.PlaylistV2 is not { } playlist) throw Unexpected("fetchPlaylist");

		List<CollectionTrack> tracks = [];

		foreach (Entry? entry in playlist.Content?.Items ?? []) {
			if (Track(entry?.ItemV2?.Data, entry?.AddedAt, tracks.Count + 1) is { } track) tracks.Add(track);
		}

		Named? owner = playlist.OwnerV2?.Data;
		string name = owner?.Name ?? string.Empty;
		string? image = playlist.Images?.Items is [{ } first, ..] ? first.Largest() : null;
		return new Collection(uri, LibraryKind.Playlist, playlist.Name ?? string.Empty, Html.Strip(playlist.Description), name, image, playlist.Content?.TotalCount ?? 0, [.. tracks], null) { OwnerUris = [owner?.Uri ?? string.Empty], OwnerNames = [name] };
	}

	private static async Task<Collection> AlbumAsync(PathfinderClient client, string uri, int offset, int limit, CancellationToken cancellation) {
		string quoted = JsonSerializer.Serialize(uri, PathfinderJson.Default.String);
		CollectionReply? reply = await client.QueryAsync("getAlbum", $"{{\"uri\":{quoted},\"locale\":\"\",\"offset\":{offset},\"limit\":{limit}}}", PathfinderJson.Default.Collection, cancellation);

		if (reply?.AlbumUnion is not { } album) throw Unexpected("getAlbum");

		List<CollectionTrack> tracks = [];
		string name = album.Name ?? string.Empty;
		string? cover = album.CoverArt?.Largest();

		foreach (TrackEntry? entry in album.TracksV2?.Items ?? []) {
			if (entry?.Track is not { } track) continue;

			(string[] artistUris, string[] artistNames) = ArtistRefs.Read(track.Artists);
			tracks.Add(new CollectionTrack(track.Uri ?? string.Empty, track.Name ?? string.Empty, string.Join(", ", artistNames), name, uri, cover, Length.Of(track.Duration), null, track.Playability?.Playable != false, track.TrackNumber is > 0 and int number ? number : tracks.Count + 1) { ArtistUris = artistUris, ArtistNames = artistNames });
		}

		(string[] ownerUris, string[] ownerNames) = ArtistRefs.Read(album.Artists);
		string year = album.Date?.Parsed?.Year.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
		return new Collection(uri, LibraryKind.Album, name, album.Type ?? string.Empty, string.Join(", ", ownerNames), cover, album.TracksV2?.TotalCount ?? 0, [.. tracks], year) { OwnerUris = ownerUris, OwnerNames = ownerNames };
	}

	private static async Task<Collection> LikedSongsAsync(PathfinderClient client, string uri, int offset, int limit, CancellationToken cancellation) {
		MeReply? reply = await client.QueryAsync("fetchLibraryTracks", $"{{\"offset\":{offset},\"limit\":{limit}}}", PathfinderJson.Default.Mine, cancellation);

		if (reply?.Me?.Library?.Tracks is not { } library) throw Unexpected("fetchLibraryTracks");

		List<CollectionTrack> tracks = [];

		foreach (LikedEntry? entry in library.Items ?? []) {
			if (Track(entry?.Track?.Data, entry?.AddedAt, tracks.Count + 1, entry?.Track?.RawUri) is { } track) tracks.Add(track);
		}

		return new Collection(uri, LibraryKind.LikedSongs, "Liked Songs", string.Empty, string.Empty, LikedCover, library.TotalCount ?? 0, [.. tracks], null);
	}

	private static CollectionTrack? Track(Item? track, Moment? added, int number, string? fallbackUri = null) {
		if (track is null || (track.Uri ?? fallbackUri) is not { Length: > 0 } uri) return null;

		AlbumRef? album = track.AlbumOfTrack;
		(string[] artistUris, string[] artistNames) = ArtistRefs.Read(track.Artists);
		return new CollectionTrack(uri, track.Name ?? string.Empty, string.Join(", ", artistNames), album?.Name ?? string.Empty, album?.Uri, album?.CoverArt?.Smallest(ThumbnailWidth), Length.Of(track.TrackDuration ?? track.Duration), added?.Parsed, track.Playability?.Playable != false, number) { ArtistUris = artistUris, ArtistNames = artistNames };
	}

	private static InvalidDataException Unexpected(string operation) => new($"Spotify returned an unexpected {operation} response.");
}
