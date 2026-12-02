namespace Tempo.Common.Spotify;

public enum EntityKind : byte
{
	Query,
	Track,
	Artist,
	Album,
	Playlist,
	Podcast,
	Episode,
	Profile,
	Genre,
}

public sealed record Entity(EntityKind Kind, string Uri, string Name, string Subtitle, string? ImageUrl, TimeSpan Duration, string? AlbumName = null);

public sealed record SearchResults(string Query, Entity? Top, Entity[] Tracks, Entity[] Artists, Entity[] Albums, Entity[] Playlists, Entity[] Podcasts, Entity[] Episodes, Entity[] Profiles, Entity[] Genres);
