namespace Tempo.Common.Spotify;

public enum LibraryKind : byte
{
	Playlist,
	Album,
	Artist,
	Folder,
	LikedSongs,
	LocalFiles,
	Other,
}

public sealed record LibraryItem(string Uri, string Name, string Subtitle, string? ImageUrl, LibraryKind Kind, bool Pinned);

public sealed record LibraryOption(string Id, string Name);

public sealed record LibraryPage(LibraryItem[] Items, LibraryOption[] Filters, LibraryOption[] SortOrders, string? SortOrder, int Total);
