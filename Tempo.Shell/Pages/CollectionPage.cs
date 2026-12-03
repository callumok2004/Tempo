using System.Globalization;

using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Pages;

public sealed class CollectionPage : ScrollPage
{
	private const int PageSize = 100;
	private const float HeaderHeight = 300f;
	private const float CoverSize = 232f;
	private const float ActionsHeight = 96f;
	private const float TableHeaderHeight = 36f;
	private const float PlaySize = 56f;

	private enum SortColumn : byte
	{
		None,
		Title,
		Album,
		Added,
		Duration,
	}

	private readonly List<CollectionTrack> _tracks = [];
	private readonly List<CollectionTrack> _original = [];
	private readonly List<TrackItem> _items = [];
	private readonly PageKit _kit;
	private readonly TableHeader _table;

	private SortColumn _sort;
	private bool _descending;
	private Collection? _collection;
	private CancellationTokenSource? _load;
	private string? _status;
	private int _selected = -1;
	private HeaderImage? _headerImage;

	private HeaderImage _header => _headerImage ??= new HeaderImage(this);

	public CollectionPage() {
		_kit = new PageKit(this, entity => Navigator.Open?.Invoke(entity.Uri));
		_table = new TableHeader();
		_table.Number.Clicked = () => CycleSort(SortColumn.None);
		_table.Title.Clicked = () => CycleSort(SortColumn.Title);
		_table.Album.Clicked = () => CycleSort(SortColumn.Album);
		_table.Added.Clicked = () => CycleSort(SortColumn.Added);
		_table.Duration.Clicked = () => CycleSort(SortColumn.Duration);
		AddChild(_table);
	}

	public string? Uri { get; private set; }

	protected override float WheelStep => TrackRow.Height * 3f;

	public void Open(string uri) {
		if (uri == Uri && _status is null) return;

		Uri = uri;
		_collection = null;
		_tracks.Clear();
		_original.Clear();
		_items.Clear();
		_sort = SortColumn.None;
		_status = "Loading...";
		_selected = -1;
		ScrollToTop();

		CancellationTokenSource load = new();
		Interlocked.Exchange(ref _load, load)?.Cancel();

		_saved = false;

		if (!uri.Contains(":collection", StringComparison.Ordinal)) {
			_ = Task.Run(async () => {
				try {
					bool saved = (await Catalog.AreSavedAsync([uri], load.Token)) is [true];

					Host.Post(() => {
						if (load.IsCancellationRequested) return;

						_saved = saved;
						Repaint();
					});
				}
				catch (OperationCanceledException) {
				}
				catch (Exception exception) {
					Tempo.Core.Log.Write($"Collection saved check: {exception.Message}");
				}
			});
		}

		_ = Task.Run(async () => {
			try {
				for (int offset = 0; ; offset += PageSize) {
					Collection collection = await Catalog.GetCollectionAsync(uri, offset, PageSize, load.Token);
					bool done = collection.Tracks.Length == 0 || offset + collection.Tracks.Length >= collection.TotalCount;

					Host.Post(() => {
						if (load.IsCancellationRequested) return;

						_collection ??= collection;
						_original.AddRange(collection.Tracks);
						ApplySort();
						_status = null;
						Refresh();
					});

					if (done) return;
				}
			}
			catch (OperationCanceledException) when (load.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => {
					_status = $"Couldn't load this page: {exception.Message}";
					Refresh();
				});
			}
		});
	}

	private bool ShowsAlbum => _collection?.Kind != LibraryKind.Album;

	private bool ShowsAdded => _collection?.Kind is LibraryKind.Playlist or LibraryKind.LikedSongs;

	private void ApplySort() {
		_tracks.Clear();
		_tracks.AddRange(_original);

		Comparison<CollectionTrack>? comparison = _sort switch {
			SortColumn.Title => (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase),
			SortColumn.Album => (a, b) => string.Compare(a.Album, b.Album, StringComparison.CurrentCultureIgnoreCase),
			SortColumn.Added => (a, b) => Nullable.Compare(a.AddedAt, b.AddedAt),
			SortColumn.Duration => (a, b) => a.Duration.CompareTo(b.Duration),
			_ => null,
		};

		if (comparison is not null) {
			List<CollectionTrack> sorted = [.. _tracks.Order(Comparer<CollectionTrack>.Create(comparison))];

			if (_descending) sorted.Reverse();

			_tracks.Clear();
			_tracks.AddRange(sorted);
		}

		bool album = _collection?.Kind == LibraryKind.Album;
		bool added = ShowsAdded;
		_items.Clear();

		for (int i = 0; i < _tracks.Count; i++) {
			CollectionTrack track = _tracks[i];
			string? date = added && track.AddedAt is { } at ? Added(at) : null;
			_items.Add(new TrackItem(track.Uri, track.Name, track.ImageUrl, track.ArtistNames, track.ArtistUris, track.Artists, track.Album, track.AlbumUri, date, track.Duration, track.Playable, false, album ? track.Number : i + 1));
		}
	}

	private void CycleSort(SortColumn column) {
		if (column == SortColumn.None) _sort = SortColumn.None;
		else if (_sort != column) {
			_sort = column;
			_descending = false;
		}
		else if (!_descending) _descending = true;
		else _sort = SortColumn.None;

		_selected = -1;
		ApplySort();
		Refresh();
	}

	protected override bool OnPagePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Right || Uri is null || y >= ((HeaderHeight + ActionsHeight) * Scale) - Scroll) return false;

		ContextMenus.Collection(this, x, y, Uri, false);
		return true;
	}

	private void PlayCollection() {
		if (Uri is null) return;

		if (Player.GetTrack() is not null && IsPlayingHere() && Player.GetState() is PlaybackState.Playing or PlaybackState.Paused) Player.TogglePause();
		else if (_tracks.Find(track => track.Playable) is { } first) Player.PlayContext(Uri, first.Uri, [.. _tracks.Where(track => track.Playable).Select(track => track.Uri)]);
		else Player.Play(Uri);
	}

	private bool IsPlayingHere() {
		string? playing = Player.GetTrack()?.Uri;
		return playing is not null && _tracks.Exists(track => track.Uri == playing);
	}

	private void PlayTrack(int index) {
		if (index < 0 || index >= _tracks.Count || !_tracks[index].Playable) return;

		_selected = index;

		if (Uri is null) Player.Play(_tracks[index].Uri);
		else Player.PlayContext(Uri, _tracks[index].Uri, [.. _tracks.Where(track => track.Playable).Select(track => track.Uri)]);

		Refresh();
	}

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		float scale = Scale;
		_kit.Begin();

		if (_collection is not { } collection) {
			_table.Visible = false;
			painter.Text(painter.GetUi(14f), _status ?? string.Empty, _kit.Left, top + _kit.Left, 32f * scale, Theme.DescriptionForeground);
			_kit.End();
			return 0f;
		}

		PaintHeader(painter, collection, top, scale);
		PaintActions(top, scale);

		float row = TrackRow.Height * scale;
		float listCardTop = top + ((HeaderHeight + ActionsHeight) * scale);
		float listCardHeight = (TableHeaderHeight * scale) + (_tracks.Count * row) + (12f * scale);
		painter.FillRoundedRectangle((12f * scale), listCardTop, Wide - (24f * scale), listCardHeight, Lucid.MediumRadius * scale, Theme.CardBackground);
		painter.StrokeRoundedRectangle((12.5f * scale), listCardTop + (0.5f * scale), Wide - (25f * scale), listCardHeight - scale, Lucid.MediumRadius * scale, scale, Theme.CardBorder);

		float listTop = listCardTop + (TableHeaderHeight * scale);
		float albumAt = ShowsAlbum ? (ShowsAdded ? 0.45f : 0.55f) : -1f;
		float extraAt = ShowsAdded ? 0.72f : -1f;
		_kit.Tracks(_items, listTop, PlayTrack, index => index == _selected, index => {
			_selected = index;
			Refresh();
		}, albumAt, extraAt, art: ShowsAlbum);

		PlaceTable(listCardTop, scale, albumAt, extraAt);
		_kit.End();
		_table.MoveToFront();

		return listTop + (_tracks.Count * row) + (48f * scale);
	}

	private void PlaceTable(float top, float scale, float albumAt, float extraAt) {
		bool sticky = top < 0f;
		float left = _kit.Left;
		float width = _kit.Width;

		_table.Visible = true;
		_table.Sticky = sticky;
		_table.SetBounds(0f, MathF.Max(0f, top), Wide, TableHeaderHeight * scale);
		_table.Layout(left, width, ShowsAlbum ? left + (width * albumAt) : -1f, ShowsAdded ? left + (width * extraAt) : -1f);
		_table.Title.Active = _sort == SortColumn.Title;
		_table.Album.Active = _sort == SortColumn.Album;
		_table.Added.Active = _sort == SortColumn.Added;
		_table.Duration.Active = _sort == SortColumn.Duration;

		foreach (ColumnHeader header in (ReadOnlySpan<ColumnHeader>)[_table.Title, _table.Album, _table.Added, _table.Duration]) header.Descending = _descending;
	}

	private void PaintHeader(Canvas painter, Collection collection, float top, float scale) {
		float screenTop = top;
		float height = HeaderHeight * scale;
		float inset = 12f * scale;
		float cardRadius = Lucid.MediumRadius * scale;
		float cardX = inset;
		float cardY = screenTop + inset;
		float cardWidth = Wide - (inset * 2f);
		float cardHeight = height - inset;

		painter.PushRoundedClip(cardX, cardY, cardWidth, cardHeight, cardRadius);

		string? image = collection.ImageUrl;
		painter.Custom((target, ox, oy) => {
			if (!_header.Draw(target, image, ox + cardX, oy + cardY, cardWidth, cardHeight)) target.FillRectangle(ox + cardX, oy + cardY, cardWidth, cardHeight, Theme.Accent.WithAlpha(0.14f));
		});

		painter.PopRoundedClip();
		painter.StrokeRoundedRectangle(cardX + (0.5f * scale), cardY + (0.5f * scale), cardWidth - scale, cardHeight - scale, cardRadius, scale, Theme.CardBorder);

		float cover = CoverSize * scale;
		float coverX = _kit.Left;
		float coverY = screenTop + height - cover - _kit.Left;
		painter.Image(collection.ImageUrl, coverX, coverY, cover, cover, collection.Kind == LibraryKind.Artist ? cover / 2f : 6f * scale);

		float textX = coverX + cover + _kit.Left;
		float textWidth = Wide - _kit.Left - textX;
		string kind = collection.Kind switch {
			LibraryKind.Album => collection.Description.Length > 0 ? Capitalise(collection.Description) : "Album",
			LibraryKind.LikedSongs => "Playlist",
			_ => "Public Playlist",
		};

		painter.Text(painter.GetUi(13f), kind, textX, coverY + (cover * 0.18f), 20f * scale, Theme.Foreground);

		ITextFont titleFont = PageKit.TitleFont(painter, collection.Name, textWidth, [72f, 56f, 44f, 32f, 24f]);
		painter.PushClip(textX, screenTop, textWidth, height);
		painter.Text(titleFont, collection.Name, textX, coverY + (cover * 0.18f) + (22f * scale), titleFont.GetLineHeight(), Theme.Foreground);
		painter.PopClip();

		float metaY = coverY + cover - (24f * scale);

		if (collection.Kind == LibraryKind.Playlist && collection.Description.Length > 0) {
			painter.PushClip(textX, screenTop, textWidth, height);
			painter.Text(painter.GetUi(13f), collection.Description, textX, metaY - (26f * scale), 20f * scale, Theme.DescriptionForeground);
			painter.PopClip();
		}

		ITextFont strong = painter.GetUi(14f, strong: true);
		ITextFont meta = painter.GetUi(14f);
		float line = 24f * scale;
		float x = textX;
		float right = textX + textWidth;
		string[] names = collection.OwnerNames;

		for (int i = 0; i < names.Length; i++) {
			if (i > 0) {
				painter.Text(strong, ", ", x, metaY, line, Theme.Foreground);
				x += strong.Measure(", ");
			}

			if (x + strong.Measure(names[i]) > right) break;

			string? target = i < collection.OwnerUris.Length ? collection.OwnerUris[i] : null;

			if (Navigator.CanOpen(target)) x += _kit.Link(names[i], () => Navigator.Open?.Invoke(target!), x, metaY, line, bright: true);
			else {
				painter.Text(strong, names[i], x, metaY, line, Theme.Foreground);
				x += strong.Measure(names[i]);
			}
		}

		painter.PushClip(x, screenTop, MathF.Max(0f, right - x), height);
		painter.Text(meta, names.Length > 0 ? Meta(collection, false) : Meta(collection, true), x, metaY, line, Theme.Foreground);
		painter.PopClip();
	}

	private string Meta(Collection collection, bool withOwner) {
		TimeSpan total = TimeSpan.Zero;

		foreach (CollectionTrack track in _tracks) total += track.Duration;

		string songs = collection.TotalCount == 1 ? "1 song" : $"{collection.TotalCount.ToString("N0", CultureInfo.InvariantCulture)} songs";
		string length = total.TotalHours >= 1 ? $"{(int)total.TotalHours} hr {total.Minutes} min" : $"{total.Minutes} min {total.Seconds} sec";
		string owner = collection.Kind == LibraryKind.LikedSongs ? Session.GetUsername() ?? string.Empty : collection.Owner;
		string year = collection.Year is { Length: > 0 } value ? $" • {value}" : string.Empty;

		return withOwner ? $"{owner}{year} • {songs}, {length}" : $"{year} • {songs}, {length}";
	}

	private bool _saved;

	private bool CanSave => _collection is { } collection && collection.Kind is LibraryKind.Album or LibraryKind.Playlist && !(collection.Kind == LibraryKind.Playlist && collection.OwnerUris is [var owner, ..] && Session.GetUsername() is { } user && owner == $"spotify:user:{user}");

	private void ToggleSave() {
		if (Uri is not { } uri) return;

		_saved = !_saved;
		bool saved = _saved;
		Repaint();

		_ = Task.Run(async () => {
			try {
				await (saved ? Catalog.SaveAsync([uri], CancellationToken.None) : Catalog.RemoveAsync([uri], CancellationToken.None));
				Host.Post(() => ContextMenus.LibraryChanged?.Invoke());
			}
			catch (Exception exception) {
				Tempo.Core.Log.Write($"Library save failed: {exception.Message}");
				Host.Post(() => {
					_saved = !saved;
					Repaint();
				});
			}
		});
	}

	private void PaintActions(float top, float scale) {
		float size = PlaySize * scale;
		float x = _kit.Left;
		float y = top + (HeaderHeight * scale) + (((ActionsHeight * scale) - size) / 2f);
		float centre = y + (size / 2f);
		float glyph = 40f * scale;

		_kit.PlayButton(() => IsPlayingHere() && Player.GetState() == PlaybackState.Playing ? "pause" : "play", PlayCollection, x, y, size);
		_kit.Glyph("shuffle", static () => Player.SetShuffle(!Player.GetShuffle()), x + size + (12f * scale), centre - (glyph / 2f), glyph).ActiveSource = static () => Player.GetShuffle();

		float moreX = x + size + glyph + (24f * scale);

		if (CanSave) {
			GlyphButton save = _kit.Glyph("add-circle", ToggleSave, moreX, centre - (glyph / 2f), glyph, 30f);
			save.IconSource = () => _saved ? "saved" : "add-circle";
			save.ActiveSource = () => _saved;
			save.Tip = "Save to Your Library";
			moreX += glyph + (12f * scale);
		}

		_kit.Glyph("more", () => {
			if (Uri is { } uri) ContextMenus.Collection(this, moreX + (glyph / 2f), centre, uri, false);
		}, moreX, centre - (glyph / 2f), glyph);
	}

	private static string Added(DateTimeOffset date) {
		TimeSpan age = DateTimeOffset.UtcNow - date;

		if (age.TotalDays < 1) return age.TotalHours < 1 ? $"{Math.Max(1, (int)age.TotalMinutes)} minutes ago" : $"{(int)age.TotalHours} hours ago";

		if (age.TotalDays < 30) return (int)age.TotalDays == 1 ? "1 day ago" : $"{(int)age.TotalDays} days ago";

		return date.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
	}

	private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..].ToLowerInvariant();
}
