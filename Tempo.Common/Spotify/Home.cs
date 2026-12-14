namespace Tempo.Common.Spotify;

public enum HomeSectionKind : byte
{
	Shelf,
	Shortcuts,
	Baseline,
	Spotlight,
}

public sealed record HomeSection(string Title, Entity[] Items, HomeSectionKind Kind = HomeSectionKind.Shelf, string? Uri = null, int Total = 0)
{
	public string[] Labels { get; init; } = [];
}
