using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Tempo.Protocol.Pathfinder;

public sealed class Tolerant<T> : JsonConverter<T> where T : class
{
	public override T? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) {
		Utf8JsonReader start = reader;

		try {
			return JsonSerializer.Deserialize(ref reader, (JsonTypeInfo<T>)PathfinderJson.Default.GetTypeInfo(typeof(T))!);
		}
		catch (JsonException exception) {
			Tempo.Core.Log.Write($"Pathfinder: skipped an unexpected {typeof(T).Name}: {exception.Message}");
			reader = start;
			reader.Skip();
			return null;
		}
	}

	public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => throw new NotSupportedException();
}

public sealed class Reply<T> where T : class
{
	public T? Data { get; set; }

	public JsonElement? Errors { get; set; }
}

public sealed class Listing<T> where T : class
{
	public T?[]? Items { get; set; }

	public int? TotalCount { get; set; }

	public Paging? PagingInfo { get; set; }
}

public sealed class Paging
{
	public int? NextOffset { get; set; }
}

public sealed class Source
{
	public string? Url { get; set; }

	public int? Width { get; set; }
}

public sealed class Picture
{
	public Source?[]? Sources { get; set; }

	private string? First => Sources is [{ } first, ..] ? first.Url : null;

	public string? Smallest(int least, int unknown = 300) {
		Source? best = null;
		int bestWidth = int.MaxValue;

		foreach (Source? source in Sources ?? []) {
			int width = source?.Width ?? unknown;

			if (width < least || width >= bestWidth) continue;

			bestWidth = width;
			best = source;
		}

		return best?.Url ?? First;
	}

	public string? Largest(int most = int.MaxValue, int unknown = 300) {
		Source? best = null;
		int bestWidth = 0;

		foreach (Source? source in Sources ?? []) {
			int width = source?.Width ?? unknown;

			if (width > most || width <= bestWidth) continue;

			bestWidth = width;
			best = source;
		}

		return best?.Url ?? First;
	}
}

public sealed class Label
{
	public string? TransformedLabel { get; set; }

	public string? Text { get; set; }
}

public sealed class Moment
{
	public int? Year { get; set; }

	public string? IsoString { get; set; }

	[JsonIgnore]
	public DateTimeOffset? Parsed => DateTimeOffset.TryParse(IsoString, out DateTimeOffset parsed) ? parsed : null;
}

public sealed class Length
{
	public long? TotalMilliseconds { get; set; }

	public static TimeSpan Of(Length? length) => TimeSpan.FromMilliseconds(length?.TotalMilliseconds ?? 0);
}

public sealed class Named
{
	public string? Uri { get; set; }

	public string? Name { get; set; }
}

public sealed class NamedHolder
{
	public Named? Data { get; set; }
}

public sealed class Biography
{
	public string? Text { get; set; }
}

public sealed class Profile
{
	public string? Name { get; set; }

	public bool? Verified { get; set; }

	public Biography? Biography { get; set; }
}

public sealed class Visuals
{
	public Picture? AvatarImage { get; set; }

	public Picture? HeaderImage { get; set; }

	public Listing<Picture>? Gallery { get; set; }
}

public sealed class ArtistRef
{
	public string? Uri { get; set; }

	public Profile? Profile { get; set; }

	public Visuals? Visuals { get; set; }
}

public sealed class AlbumRef
{
	public string? Uri { get; set; }

	public string? Name { get; set; }

	public Picture? CoverArt { get; set; }

	public Moment? Date { get; set; }
}

public sealed class Playability
{
	public bool? Playable { get; set; }
}

public sealed class Rating
{
	public string? Label { get; set; }
}

public sealed class Card
{
	public Label? Title { get; set; }

	public Picture? Artwork { get; set; }
}

public sealed class Item
{
	[JsonPropertyName("__typename")]
	public string? Typename { get; set; }

	public string? Uri { get; set; }

	public string? Name { get; set; }

	public string? Text { get; set; }

	public string? DisplayName { get; set; }

	public string? Description { get; set; }

	public string? Type { get; set; }

	public Profile? Profile { get; set; }

	public Visuals? Visuals { get; set; }

	public Picture? CoverArt { get; set; }

	public Picture? Image { get; set; }

	public Picture? Avatar { get; set; }

	public Listing<Picture>? Images { get; set; }

	public AlbumRef? AlbumOfTrack { get; set; }

	public Length? Duration { get; set; }

	public Length? TrackDuration { get; set; }

	public Playability? Playability { get; set; }

	public Rating? ContentRating { get; set; }

	public Listing<ArtistRef>? Artists { get; set; }

	public Moment? Date { get; set; }

	public NamedHolder? OwnerV2 { get; set; }

	public Named? Publisher { get; set; }

	public NamedHolder? PodcastV2 { get; set; }

	public Listing<Item>? Releases { get; set; }

	public Item? Data { get; set; }

	public Card? CardRepresentation { get; set; }

	public long? Playcount { get; set; }

	public int? TrackNumber { get; set; }

	public int? Count { get; set; }

	public int? PlaylistCount { get; set; }
}

public sealed class Hit
{
	[JsonPropertyName("__typename")]
	public string? Typename { get; set; }

	[JsonPropertyName("_uri")]
	public string? RawUri { get; set; }

	[JsonConverter(typeof(Tolerant<Item>))]
	public Item? Data { get; set; }
}

public sealed class Entry
{
	public string? Uri { get; set; }

	public bool? Pinned { get; set; }

	public Moment? AddedAt { get; set; }

	public Hit? Content { get; set; }

	public Hit? Item { get; set; }

	public Hit? ItemV2 { get; set; }
}

public sealed class LikedEntry
{
	public Moment? AddedAt { get; set; }

	public Hit? Track { get; set; }
}

public sealed class TrackEntry
{
	[JsonConverter(typeof(Tolerant<Item>))]
	public Item? Track { get; set; }
}

public sealed class SectionInfo
{
	[JsonPropertyName("__typename")]
	public string? Typename { get; set; }

	public Label? Title { get; set; }

	public Label? Subtitle { get; set; }
}

public sealed class Section
{
	public string? Uri { get; set; }

	public string? TargetLocation { get; set; }

	[JsonConverter(typeof(Tolerant<SectionInfo>))]
	public SectionInfo? Data { get; set; }

	public Listing<Entry>? SectionItems { get; set; }
}

public sealed class SectionContainer
{
	public Listing<Section>? Sections { get; set; }
}

public sealed class HomeRoot
{
	public SectionContainer? SectionContainer { get; set; }
}

public sealed class HomeSections
{
	public Section?[]? Sections { get; set; }
}

public sealed class HomeReply
{
	public HomeRoot? Home { get; set; }

	public HomeSections? HomeSections { get; set; }
}

public sealed class Tint
{
	public string? Hex { get; set; }
}

public sealed class BrowseHeader
{
	public Label? Title { get; set; }

	public Label? Subtitle { get; set; }

	public Tint? Color { get; set; }

	public Picture? BackgroundImage { get; set; }
}

public sealed class BrowseRoot
{
	public BrowseHeader? Header { get; set; }

	public Listing<Section>? Sections { get; set; }
}

public sealed class BrowseReply
{
	public BrowseRoot? Browse { get; set; }

	public Section? BrowseSection { get; set; }
}

public sealed class Choice
{
	public string? Id { get; set; }

	public string? Name { get; set; }
}

public sealed class LibraryList
{
	[JsonPropertyName("__typename")]
	public string? Typename { get; set; }

	public int? TotalCount { get; set; }

	public Choice? SelectedSortOrder { get; set; }

	public Entry?[]? Items { get; set; }

	public Choice?[]? AvailableFilters { get; set; }

	public Choice?[]? AvailableSortOrders { get; set; }
}

public sealed class LikedTracks
{
	public Listing<LikedEntry>? Tracks { get; set; }
}

public sealed class TopContent
{
	public Listing<Item>? TopArtists { get; set; }

	public Listing<Item>? TopTracks { get; set; }
}

public sealed class Me
{
	public LibraryList? LibraryV3 { get; set; }

	public LikedTracks? Library { get; set; }

	public TopContent? Profile { get; set; }
}

public sealed class MeReply
{
	public Me? Me { get; set; }
}

public sealed class PlaylistRoot
{
	public string? Name { get; set; }

	public string? Description { get; set; }

	public Listing<Picture>? Images { get; set; }

	public NamedHolder? OwnerV2 { get; set; }

	public Listing<Entry>? Content { get; set; }
}

public sealed class AlbumRoot
{
	public string? Name { get; set; }

	public string? Type { get; set; }

	public Picture? CoverArt { get; set; }

	public Moment? Date { get; set; }

	public Listing<ArtistRef>? Artists { get; set; }

	public Listing<TrackEntry>? TracksV2 { get; set; }
}

public sealed class CollectionReply
{
	public PlaylistRoot? PlaylistV2 { get; set; }

	public AlbumRoot? AlbumUnion { get; set; }
}

public sealed class TopResults
{
	public Entry?[]? ItemsV2 { get; set; }
}

public sealed class SearchRoot
{
	public TopResults? TopResultsV2 { get; set; }

	public Listing<Entry>? TracksV2 { get; set; }

	public Listing<Hit>? Artists { get; set; }

	public Listing<Hit>? AlbumsV2 { get; set; }

	public Listing<Hit>? Playlists { get; set; }

	public Listing<Hit>? Podcasts { get; set; }

	public Listing<Hit>? Episodes { get; set; }

	public Listing<Hit>? Users { get; set; }

	public Listing<Hit>? Genres { get; set; }
}

public sealed class SearchReply
{
	public SearchRoot? SearchV2 { get; set; }
}

public sealed class Stats
{
	public long? MonthlyListeners { get; set; }

	public long? Followers { get; set; }
}

public sealed class PictureHolder
{
	public Picture? Data { get; set; }
}

public sealed class Discography
{
	public Listing<TrackEntry>? TopTracks { get; set; }

	public Listing<Item>? PopularReleasesAlbums { get; set; }

	public Listing<Item>? Albums { get; set; }

	public Listing<Item>? Singles { get; set; }

	public Listing<Item>? Compilations { get; set; }

	public Item? Latest { get; set; }
}

public sealed class RelatedContent
{
	public Listing<ArtistRef>? RelatedArtists { get; set; }

	public Listing<Item>? AppearsOn { get; set; }

	public Listing<Hit>? DiscoveredOnV2 { get; set; }
}

public sealed class ArtistRoot
{
	public Profile? Profile { get; set; }

	public Stats? Stats { get; set; }

	public PictureHolder? HeaderImage { get; set; }

	public Visuals? Visuals { get; set; }

	public Discography? Discography { get; set; }

	public RelatedContent? RelatedContent { get; set; }
}

public sealed class Contributor
{
	public string? Name { get; set; }

	public string? Role { get; set; }

	public string? Uri { get; set; }
}

public sealed class Credits
{
	public Listing<Contributor>? Contributors { get; set; }
}

public sealed class TrackRoot
{
	public string? Name { get; set; }

	public Listing<ArtistRef>? FirstArtist { get; set; }

	public Listing<ArtistRef>? OtherArtists { get; set; }

	public AlbumRef? AlbumOfTrack { get; set; }

	public Length? Duration { get; set; }

	public Rating? ContentRating { get; set; }

	public Credits? CreditsTrait { get; set; }

	public long? Playcount { get; set; }
}

public sealed class UnionReply
{
	public ArtistRoot? ArtistUnion { get; set; }

	public TrackRoot? TrackUnion { get; set; }
}
