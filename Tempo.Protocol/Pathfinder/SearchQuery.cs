using System.Globalization;
using System.Text.Json;

using Tempo.Common.Spotify;

namespace Tempo.Protocol.Pathfinder;

public static class SearchQuery
{
	public const int CardWidth = 150;

	public static async Task<Entity[]> SuggestAsync(PathfinderClient client, string query, CancellationToken cancellation) {
		string term = JsonSerializer.Serialize(query, PathfinderJson.Default.String);
		SearchReply? reply = await client.QueryAsync("searchSuggestions", $"{{\"query\":{term},\"limit\":30,\"numberOfTopResults\":30,\"offset\":0,\"includeAuthors\":false,\"includeAudiobooks\":false,\"includePreReleases\":false}}", PathfinderJson.Default.Search, cancellation);

		List<Entity> entities = [];

		foreach (Entry? entry in reply?.SearchV2?.TopResultsV2?.ItemsV2 ?? []) {
			if (entry?.Item is not { Data: { } data } hit) continue;

			if (hit.Typename == "SearchAutoCompleteEntity") {
				if (data.Text is { Length: > 0 } text) entities.Add(new Entity(EntityKind.Query, data.Uri ?? string.Empty, text, string.Empty, null, TimeSpan.Zero));
			}
			else if (Parse(data) is { } entity) entities.Add(entity);
		}

		return [.. entities];
	}

	public static async Task<SearchResults> SearchAsync(PathfinderClient client, string query, CancellationToken cancellation) {
		string term = JsonSerializer.Serialize(query, PathfinderJson.Default.String);
		SearchReply? reply = await client.QueryAsync("searchDesktop", $"{{\"searchTerm\":{term},\"offset\":0,\"limit\":10,\"numberOfTopResults\":5,\"includeAudiobooks\":false,\"includeArtistHasConcertsField\":false,\"includePreReleases\":false,\"includeLocalConcertsField\":false,\"includeAuthors\":false}}", PathfinderJson.Default.Search, cancellation);

		if (reply?.SearchV2 is not { } search) return new SearchResults(query, null, [], [], [], [], [], [], [], []);

		Entity? top = null;

		foreach (Entry? entry in search.TopResultsV2?.ItemsV2 ?? []) {
			if ((top = Parse(entry?.Item?.Data)) is not null) break;
		}

		List<Entity> tracks = [];

		foreach (Entry? entry in search.TracksV2?.Items ?? []) {
			if (Parse(entry?.Item?.Data) is { } track) tracks.Add(track);
		}

		return new SearchResults(query, top ?? (tracks.Count > 0 ? tracks[0] : null), [.. tracks], Collect(search.Artists), Collect(search.AlbumsV2), Collect(search.Playlists), Collect(search.Podcasts), Collect(search.Episodes), Collect(search.Users), Collect(search.Genres));
	}

	public static Entity[] Collect(Listing<Hit>? listing) {
		List<Entity> entities = [];

		foreach (Hit? hit in listing?.Items ?? []) {
			if (Parse(hit?.Data) is { } entity) entities.Add(entity);
		}

		return [.. entities];
	}

	public static Entity? Parse(Item? data) {
		if (data is null) return null;

		string uri = data.Uri ?? string.Empty;
		string name = data.Name ?? string.Empty;

		switch (data.Typename) {
			case "Track":
				(string[] artistUris, string[] artistNames) = ArtistRefs.Read(data.Artists);
				return new Entity(EntityKind.Track, uri, name, string.Join(", ", artistNames), data.AlbumOfTrack?.CoverArt?.Smallest(CardWidth), Length.Of(data.Duration), data.AlbumOfTrack?.Name ?? string.Empty) { ArtistUris = artistUris, ArtistNames = artistNames, AlbumUri = data.AlbumOfTrack?.Uri };
			case "Artist":
				return new Entity(EntityKind.Artist, uri, data.Profile?.Name ?? string.Empty, "Artist", data.Visuals?.AvatarImage?.Smallest(CardWidth), TimeSpan.Zero);
			case "Album":
				string year = data.Date?.Year?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
				string artists = string.Join(", ", ArtistRefs.Read(data.Artists).Names);
				return new Entity(EntityKind.Album, uri, name, year.Length > 0 && artists.Length > 0 ? $"{year} • {artists}" : year + artists, data.CoverArt?.Smallest(CardWidth), TimeSpan.Zero);
			case "Playlist":
				string? image = data.Images?.Items is [{ } first, ..] ? first.Smallest(CardWidth) : null;
				return new Entity(EntityKind.Playlist, uri, name, data.OwnerV2?.Data?.Name is { Length: > 0 } owner ? $"By {owner}" : "Playlist", image, TimeSpan.Zero) { Description = Html.Strip(data.Description) };
			case "Podcast":
				return new Entity(EntityKind.Podcast, uri, name, data.Publisher?.Name ?? string.Empty, data.CoverArt?.Smallest(CardWidth), TimeSpan.Zero);
			case "Episode":
				return new Entity(EntityKind.Episode, uri, name, data.PodcastV2?.Data?.Name ?? string.Empty, data.CoverArt?.Smallest(CardWidth), Length.Of(data.Duration));
			case "User":
				return new Entity(EntityKind.Profile, uri, data.DisplayName is { Length: > 0 } display ? display : name, "Profile", data.Avatar?.Smallest(CardWidth), TimeSpan.Zero);
			case "Genre":
				return new Entity(EntityKind.Genre, uri, name, string.Empty, data.Image?.Smallest(CardWidth), TimeSpan.Zero);
			default:
				return null;
		}
	}
}
