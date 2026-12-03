namespace Tempo.Common.Spotify;

public sealed record ProfilePage(string Uri, string Name, string? ImageUrl, int FollowerCount, int FollowingCount, int PublicPlaylistCount, Entity[] Playlists, Entity[] RecentArtists)
{
	public Entity[] Following { get; init; } = [];

	public Entity[] Followers { get; init; } = [];
}
