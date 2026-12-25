using Tempo.Theming;

namespace Tempo.Common.Spotify;

public enum BrowseSectionKind : byte
{
	Shelf,
	Grid,
	Links,
}

public sealed record BrowseSection(string Title, string? Subtitle, Entity[] Items, BrowseSectionKind Kind, int Total = 0, string? MoreUri = null);

public sealed record BrowsePage(string Title, string? Subtitle, Color? Tint, string? ImageUrl, BrowseSection[] Sections, int NextOffset);
