using System.Globalization;

using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell;

public sealed class CollectionPage : CardPanel
{
	private const int PageSize = 100;
	private const float HeaderHeight = 300f;
	private const float CoverSize = 232f;
	private const float ActionsHeight = 96f;
	private const float TableHeaderHeight = 36f;
	private const float RowHeight = 56f;
	private const float Padding = 24f;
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
	private SortColumn _sort;
	private bool _descending;
	private SortColumn _hoverHeader;
	private Collection? _collection;
	private CancellationTokenSource? _load;
	private string? _status;
	private float _scroll;
	private int _hovered = -1;
	private int _selected = -1;
	private bool _hoverPlay;

	public CollectionPage() : base(string.Empty) { }

	public string? Uri { get; private set; }

	public void Open(string uri) {
		if (uri == Uri && _status is null) return;

		Uri = uri;
		_collection = null;
		_tracks.Clear();
		_original.Clear();
		_sort = SortColumn.None;
		_status = "Loading...";
		_scroll = 0f;
		_hovered = -1;
		_selected = -1;
		Repaint();

		CancellationTokenSource load = new();
		Interlocked.Exchange(ref _load, load)?.Cancel();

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
						Repaint();
					});

					if (done) return;
				}
			}
			catch (OperationCanceledException) when (load.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => {
					_status = $"Couldn't load this page: {exception.Message}";
					Repaint();
				});
			}
		});
	}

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

		if (comparison is null) return;

		List<CollectionTrack> sorted = [.. _tracks.Order(Comparer<CollectionTrack>.Create(comparison))];

		if (_descending) sorted.Reverse();

		_tracks.Clear();
		_tracks.AddRange(sorted);
	}

	private void CycleSort(SortColumn column) {
		if (column == SortColumn.None) {
			_sort = SortColumn.None;
		}
		else if (_sort != column) {
			_sort = column;
			_descending = false;
		}
		else if (!_descending) _descending = true;
		else _sort = SortColumn.None;

		_selected = -1;
		ApplySort();
		Repaint();
	}

	private float HeaderTop => MathF.Max(0f, (HeaderHeight + ActionsHeight) * Scale - _scroll);

	private SortColumn HeaderAt(float x, float y) {
		if (y < HeaderTop || y > HeaderTop + (TableHeaderHeight * Scale)) return SortColumn.None;

		(float number, float title, float album, float added, float duration) = Columns();

		if (x >= duration) return SortColumn.Duration;

		if (ShowsAdded && x >= added) return SortColumn.Added;

		if (ShowsAlbum && x >= album) return SortColumn.Album;

		return x >= title ? SortColumn.Title : SortColumn.None;
	}

	private bool OverNumberHeader(float x, float y) => y >= HeaderTop && y <= HeaderTop + (TableHeaderHeight * Scale) && x < Columns().Title;

	private bool ShowsAlbum => _collection?.Kind != LibraryKind.Album;

	private bool ShowsAdded => _collection?.Kind is LibraryKind.Playlist or LibraryKind.LikedSongs;

	private float ListTop => (HeaderHeight + ActionsHeight + TableHeaderHeight) * Scale - _scroll;

	private (float X, float Y, float Size) PlayButton {
		get {
			float scale = Scale;
			float size = PlaySize * scale;
			return (Padding * scale, (HeaderHeight * scale) + (((ActionsHeight * scale) - size) / 2f) - _scroll, size);
		}
	}

	private int RowAt(float y) {
		float top = MathF.Max(ListTop, TableHeaderHeight * Scale);

		if (y < top) return -1;

		int index = (int)((y - ListTop) / (RowHeight * Scale));
		return index >= 0 && index < _tracks.Count ? index : -1;
	}

	private bool OverPlay(float x, float y) {
		(float px, float py, float size) = PlayButton;
		float dx = x - (px + (size / 2f));
		float dy = y - (py + (size / 2f));
		return (dx * dx) + (dy * dy) <= size * size / 4f;
	}

	public override void OnCursorMoved(float x, float y) {
		SortColumn header = HeaderAt(x, y);
		int row = header == SortColumn.None && !OverNumberHeader(x, y) ? RowAt(y) : -1;
		bool play = OverPlay(x, y);

		Cursor = play || header != SortColumn.None || OverNumberHeader(x, y) ? CursorCode.Hand : CursorCode.Arrow;

		if (row == _hovered && play == _hoverPlay && header == _hoverHeader) return;

		_hovered = row;
		_hoverPlay = play;
		_hoverHeader = header;
		Repaint();
	}

	public override void OnCursorExited() {
		_hovered = -1;
		_hoverPlay = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return false;

		if (OverPlay(x, y)) {
			PlayCollection();
			return true;
		}

		if (OverNumberHeader(x, y)) {
			CycleSort(SortColumn.None);
			return true;
		}

		if (HeaderAt(x, y) is not SortColumn.None and SortColumn column) {
			CycleSort(column);
			return true;
		}

		int row = RowAt(y);

		if (row < 0) return true;

		if (x < (Padding + 40f) * Scale && row == _hovered) {
			PlayTrack(row);
			return true;
		}

		_selected = row;
		Repaint();
		return true;
	}

	public override bool OnMouseDoublePressed(MouseButton button, float x, float y) {
		int row = RowAt(y);

		if (button == MouseButton.Left && row >= 0) PlayTrack(row);

		return true;
	}

	public override bool OnMouseWheeled(int delta, float x, float y) {
		float content = ((HeaderHeight + ActionsHeight + TableHeaderHeight) * Scale) + (_tracks.Count * RowHeight * Scale) + (48f * Scale);
		float next = Math.Clamp(_scroll - (delta / 120f * RowHeight * 3f * Scale), 0f, MathF.Max(0f, content - Tall));

		if (next == _scroll) return true;

		_scroll = next;
		_hovered = -1;
		Repaint();
		return true;
	}

	private void PlayCollection() {
		if (Uri is null) return;

		if (Player.GetTrack() is not null && IsPlayingHere() && Player.GetState() is PlaybackState.Playing or PlaybackState.Paused) Player.TogglePause();
		else Player.Play(Uri);
	}

	private bool IsPlayingHere() {
		string? playing = Player.GetTrack()?.Uri;
		return playing is not null && _tracks.Exists(track => track.Uri == playing);
	}

	private void PlayTrack(int index) {
		if (index < 0 || index >= _tracks.Count || !_tracks[index].Playable) return;

		_selected = index;
		Player.Play(_tracks[index].Uri);
		Repaint();
	}

	public override void Paint(IPainter painter) {
		float scale = Scale;

		painter.PushClip(ScreenX, ScreenY, Wide, Tall);

		if (_collection is null) {
			Draw.Text(painter, painter.GetUi(14f), _status ?? string.Empty, ScreenX + (Padding * scale), ScreenY + (Padding * scale), 32f * scale, Theme.DescriptionForeground);
			painter.PopClip();
			return;
		}

		PaintHeader(painter, _collection, scale);
		PaintActions(painter, scale);
		PaintRows(painter, scale);
		PaintTableHeader(painter, scale);

		painter.PopClip();
	}

	private void PaintHeader(IPainter painter, Collection collection, float scale) {
		float top = ScreenY - _scroll;
		float height = HeaderHeight * scale;

		painter.FillRectangle(ScreenX, top, Wide, height + (ActionsHeight * scale), Theme.Accent.WithAlpha(0.12f));
		painter.FillRectangle(ScreenX, top, Wide, height, Theme.Accent.WithAlpha(0.14f));

		float cover = CoverSize * scale;
		float coverX = ScreenX + (Padding * scale);
		float coverY = top + height - cover - (Padding * scale);
		Images.Draw(painter, collection.ImageUrl, coverX, coverY, cover, cover, (collection.Kind == LibraryKind.Artist ? cover / 2f : 6f * scale), this);

		float textX = coverX + cover + (Padding * scale);
		float textWidth = ScreenX + Wide - (Padding * scale) - textX;
		string kind = collection.Kind switch {
			LibraryKind.Album => collection.Description.Length > 0 ? Capitalise(collection.Description) : "Album",
			LibraryKind.LikedSongs => "Playlist",
			_ => "Public Playlist",
		};

		Draw.Text(painter, painter.GetUi(13f), kind, textX, coverY + (cover * 0.18f), 20f * scale, Theme.Foreground);

		ITextFont titleFont = TitleFont(painter, collection.Name, textWidth);
		float titleHeight = titleFont.GetLineHeight();
		painter.PushClip(textX, top, textWidth, height);
		Draw.Text(painter, titleFont, collection.Name, textX, coverY + (cover * 0.18f) + (22f * scale), titleHeight, Theme.Foreground);
		painter.PopClip();

		float metaY = coverY + cover - (24f * scale);

		if (collection.Kind == LibraryKind.Playlist && collection.Description.Length > 0) {
			painter.PushClip(textX, top, textWidth, height);
			Draw.Text(painter, painter.GetUi(13f), collection.Description, textX, metaY - (26f * scale), 20f * scale, Theme.DescriptionForeground);
			painter.PopClip();
		}

		Draw.Text(painter, painter.GetUi(13f, strong: true), Meta(collection), textX, metaY, 24f * scale, Theme.Foreground);
	}

	private ITextFont TitleFont(IPainter painter, string title, float width) {
		foreach (float size in (ReadOnlySpan<float>)[72f, 56f, 44f, 32f, 24f]) {
			ITextFont font = painter.GetUi(size, strong: true);

			if (font.Measure(title) <= width) return font;
		}

		return painter.GetUi(24f, strong: true);
	}

	private string Meta(Collection collection) {
		TimeSpan total = TimeSpan.Zero;

		foreach (CollectionTrack track in _tracks) total += track.Duration;

		string songs = collection.TotalCount == 1 ? "1 song" : $"{collection.TotalCount.ToString("N0", CultureInfo.InvariantCulture)} songs";
		string length = total.TotalHours >= 1 ? $"{(int)total.TotalHours} hr {total.Minutes} min" : $"{total.Minutes} min {total.Seconds} sec";
		string owner = collection.Kind == LibraryKind.LikedSongs ? Session.GetUsername() ?? string.Empty : collection.Owner;
		string year = collection.Year is { Length: > 0 } value ? $" • {value}" : string.Empty;

		return $"{owner}{year} • {songs}, {length}";
	}

	private void PaintActions(IPainter painter, float scale) {
		(float x, float y, float size) = PlayButton;
		float centreX = ScreenX + x + (size / 2f);
		float centreY = ScreenY + y + (size / 2f);
		bool playing = IsPlayingHere() && Player.GetState() == PlaybackState.Playing;

		painter.FillCircle(centreX, centreY, (size / 2f) * (_hoverPlay ? 1.04f : 1f), _hoverPlay ? Theme.ButtonHoverBackground : Theme.ButtonBackground);
		Draw.Icon(painter, playing ? "pause" : "play", centreX, centreY, 24f * scale, Theme.ButtonForeground);
		Draw.Icon(painter, "shuffle", centreX + size + (8f * scale), centreY, 28f * scale, Player.GetShuffle() ? Theme.Accent : Theme.DescriptionForeground);
		Draw.Icon(painter, "more", centreX + (size * 2f), centreY, 28f * scale, Theme.DescriptionForeground);
	}

	private (float Number, float Title, float Album, float Added, float Duration) Columns() {
		float scale = Scale;
		float left = Padding * scale;
		float right = Wide - (Padding * scale);
		float width = right - left;
		float title = left + (40f * scale);
		float duration = right - (64f * scale);

		if (ShowsAdded && ShowsAlbum) return (left, title, left + (width * 0.45f), left + (width * 0.72f), duration);

		if (ShowsAlbum) return (left, title, left + (width * 0.55f), duration, duration);

		return (left, title, duration, duration, duration);
	}

	private void PaintTableHeader(IPainter painter, float scale) {
		float top = (HeaderHeight + ActionsHeight) * scale - _scroll;
		bool sticky = top < 0f;

		if (sticky) top = 0f;

		float y = ScreenY + top;
		float height = TableHeaderHeight * scale;
		(float number, float title, float album, float added, float duration) = Columns();
		ITextFont font = painter.GetUi(13f);

		if (sticky) painter.FillRectangle(ScreenX, y, Wide, height, Theme.WindowBackground.WithAlpha(0.96f));

		Draw.Text(painter, font, "#", ScreenX + number + (8f * scale), y, height, Theme.DescriptionForeground);
		HeaderLabel(painter, font, "Title", SortColumn.Title, ScreenX + title, y, height);

		if (ShowsAlbum) HeaderLabel(painter, font, "Album", SortColumn.Album, ScreenX + album, y, height);

		if (ShowsAdded) HeaderLabel(painter, font, "Date added", SortColumn.Added, ScreenX + added, y, height);

		Color clock = _sort == SortColumn.Duration ? Theme.Accent : _hoverHeader == SortColumn.Duration ? Theme.Foreground : Theme.DescriptionForeground;
		Draw.Icon(painter, "history", ScreenX + duration + (20f * scale), y + (height / 2f), 16f * scale, clock);

		if (_sort == SortColumn.Duration) Draw.Chevron(painter, ScreenX + duration + (38f * scale), y + (height / 2f), scale, !_descending);
		painter.DrawHorizontalLine(y + height - scale, ScreenX + number, ScreenX + Wide - (Padding * scale), Theme.CardBorder);
	}

	private void HeaderLabel(IPainter painter, ITextFont font, string text, SortColumn column, float x, float y, float height) {
		bool active = _sort == column;
		Color color = active ? Theme.Accent : _hoverHeader == column ? Theme.Foreground : Theme.DescriptionForeground;
		Draw.Text(painter, font, text, x, y, height, color);

		if (active) Draw.Chevron(painter, x + font.Measure(text) + (10f * Scale), y + (height / 2f), Scale, !_descending);
	}

	private void PaintRows(IPainter painter, float scale) {
		float row = RowHeight * scale;
		float listTop = ListTop;
		float clipTop = MathF.Max(listTop, TableHeaderHeight * scale);
		(float number, float title, float album, float added, float duration) = Columns();
		ITextFont name = painter.GetUi(15f);
		ITextFont body = painter.GetUi(13f);
		string? playing = Player.GetTrack()?.Uri;
		bool isPlaying = Player.GetState() == PlaybackState.Playing;
		float cover = 40f * scale;

		painter.PushClip(ScreenX, ScreenY + clipTop, Wide, Tall - clipTop);

		int first = Math.Max(0, (int)((clipTop - listTop) / row));

		for (int i = first; i < _tracks.Count; i++) {
			float y = ScreenY + listTop + (i * row);

			if (y > ScreenY + Tall) break;

			CollectionTrack track = _tracks[i];
			bool current = track.Uri == playing;
			Color dim = track.Playable ? Theme.DescriptionForeground : Theme.DisabledForeground;

			if (i == _selected) painter.FillRoundedRectangle(ScreenX + number - (8f * scale), y, Wide - ((Padding * 2f) - 16f) * scale, row, 4f * scale, Theme.ListActiveSelectionBackground);
			else if (i == _hovered) painter.FillRoundedRectangle(ScreenX + number - (8f * scale), y, Wide - ((Padding * 2f) - 16f) * scale, row, 4f * scale, Theme.ListHoverBackground);

			if (i == _hovered) Draw.Icon(painter, current && isPlaying ? "pause" : "play", ScreenX + number + (12f * scale), y + (row / 2f), 14f * scale, Theme.Foreground);
			else {
				string index = track.Number.ToString(CultureInfo.InvariantCulture);
				Draw.Text(painter, body, index, ScreenX + number + (16f * scale) - (body.Measure(index) / 2f), y, row, current ? Theme.Accent : dim);
			}

			float textX = ScreenX + title;

			if (ShowsAlbum) {
				Images.Draw(painter, track.ImageUrl, textX, y + ((row - cover) / 2f), cover, cover, 4f * scale, this);
				textX += cover + (12f * scale);
			}

			float textRight = ScreenX + (ShowsAlbum ? album : duration) - (16f * scale);
			painter.PushClip(textX, y, MathF.Max(0f, textRight - textX), row);
			Draw.Text(painter, name, track.Name, textX, y + (8f * scale), 22f * scale, current ? Theme.Accent : track.Playable ? Theme.Foreground : Theme.DisabledForeground);
			Draw.Text(painter, body, track.Artists, textX, y + (29f * scale), 20f * scale, dim);
			painter.PopClip();

			if (ShowsAlbum) {
				float albumRight = ScreenX + (ShowsAdded ? added : duration) - (16f * scale);
				painter.PushClip(ScreenX + album, y, MathF.Max(0f, albumRight - (ScreenX + album)), row);
				Draw.Text(painter, body, track.Album, ScreenX + album, y, row, dim);
				painter.PopClip();
			}

			if (ShowsAdded && track.AddedAt is { } date) Draw.Text(painter, body, Added(date), ScreenX + added, y, row, dim);

			string length = MainView.Format(track.Duration);
			Draw.Text(painter, body, length, ScreenX + Wide - (Padding * scale) - body.Measure(length) - (16f * scale), y, row, dim);
		}

		painter.PopClip();
	}

	private static string Added(DateTimeOffset date) {
		TimeSpan age = DateTimeOffset.UtcNow - date;

		if (age.TotalDays < 1) return age.TotalHours < 1 ? $"{Math.Max(1, (int)age.TotalMinutes)} minutes ago" : $"{(int)age.TotalHours} hours ago";

		if (age.TotalDays < 30) return (int)age.TotalDays == 1 ? "1 day ago" : $"{(int)age.TotalDays} days ago";

		return date.ToLocalTime().ToString("MMM d, yyyy", CultureInfo.InvariantCulture);
	}

	private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..].ToLowerInvariant();
}
