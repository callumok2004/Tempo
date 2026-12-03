namespace Tempo.Common.Spotify;

public sealed record CollectionTrack(string Uri, string Name, string Artists, string Album, string? AlbumUri, string? ImageUrl, TimeSpan Duration, DateTimeOffset? AddedAt, bool Playable, int Number)
{
	public string[] ArtistUris { get; init; } = [];

	public string[] ArtistNames { get; init; } = [];
}

public sealed record Collection(string Uri, LibraryKind Kind, string Name, string Description, string Owner, string? ImageUrl, int TotalCount, CollectionTrack[] Tracks, string? Year)
{
	public string[] OwnerNames { get; init; } = [];

	public string[] OwnerUris { get; init; } = [];
}
