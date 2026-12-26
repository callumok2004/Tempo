using System.Globalization;

using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Pages;

public sealed class TrackView : ScrollPage
{
	private const float BannerHeight = 300f;
	private const float CoverSize = 232f;
	private const float ActionsHeight = 104f;
	private const float PlaySize = 56f;
	private const int LyricPreview = 12;

	private readonly PageKit _kit;
	private readonly ControlPool<ArtistTile> _artists;
	private HeaderImage? _headerImage;

	private HeaderImage _header => _headerImage ??= new HeaderImage(this);

	private TrackPage? _track;
	private string[] _details = [];
	private Entity[] _artistEntities = [];
	private string _popularTitle = string.Empty;
	private string _releasesTitle = string.Empty;
	private ArtistPage? _artist;
	private TrackItem[] _popular = [];
	private Lyrics? _lyrics;
	private bool _saved;
	private bool _lyricsExpanded;
	private int _selected = -1;
	private CancellationTokenSource? _load;
	private string? _status;

	public TrackView(Action<Entity> open) {
		_kit = new PageKit(this, open);
		_artists = new ControlPool<ArtistTile>(this, () => new ArtistTile { Open = open });
	}

	public string? Uri { get; private set; }

	public void Open(string uri) {
		if (uri == Uri && _status is null) return;

		Uri = uri;
		_track = null;
		_artist = null;
		_popular = [];
		_lyrics = null;
		_lyricsExpanded = false;
		_selected = -1;
		_status = "Loading...";
		ScrollToTop();

		CancellationTokenSource load = new();
		Interlocked.Exchange(ref _load, load)?.Cancel();

		_ = Task.Run(async () => {
			try {
				TrackPage track = await Catalog.GetTrackPageAsync(uri, load.Token);
				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_track = track;
					_artistEntities = [.. track.Track.ArtistUris.Select((artistUri, index) => new Entity(EntityKind.Artist, artistUri, index < track.Track.ArtistNames.Length ? track.Track.ArtistNames[index] : string.Empty, "Artist", index == 0 ? track.ArtistImageUrl : null, TimeSpan.Zero))];
					_details = [track.AlbumName ?? string.Empty, track.Year, MainView.Format(track.Track.Duration), track.PlayCount > 0 ? track.PlayCount.ToString("N0", CultureInfo.InvariantCulture) : string.Empty];
					_status = null;
					Refresh();
				});

				Task<bool[]> saved = Catalog.AreSavedAsync([uri], load.Token);
				Task<ArtistPage>? artist = track.Track.ArtistUris is [{ Length: > 0 } first, ..] ? Catalog.GetArtistAsync(first, load.Token) : null;
				TrackInfo info = new(uri, [], track.Track.Name, track.AlbumName ?? string.Empty, track.Track.ArtistNames, track.Track.Duration, track.CoverUrl, []);
				Task<Lyrics?> lyrics = Content.GetLyricsAsync(info, load.Token);

				bool isSaved = await Quietly(saved, []) is [true];
				ArtistPage? artistPage = null;

				try {
					if (artist is not null) artistPage = await artist;
				}
				catch (Exception exception) when (exception is not OperationCanceledException) {
					Tempo.Core.Log.Write($"Track page: {exception.Message}");
				}

				Lyrics? lyricLines = await Quietly(lyrics, null);
				TrackItem[] popular = artistPage is null ? [] : [.. artistPage.TopTracks.Take(5).Select((top, index) => new TrackItem(top.Track.Uri, top.Track.Name, top.Track.ImageUrl, [], [], string.Empty, null, null, top.PlayCount > 0 ? top.PlayCount.ToString("N0", CultureInfo.InvariantCulture) : null, top.Track.Duration, true, top.Explicit, index + 1))];

				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_saved = isSaved;
					_artist = artistPage;
					_popular = popular;
					_popularTitle = $"Popular Tracks by {artistPage?.Name}";
					_releasesTitle = $"Popular Releases by {artistPage?.Name}";
					_lyrics = lyricLines;
					Refresh();
				});
			}
			catch (OperationCanceledException) when (load.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_status = $"Couldn't load this song: {exception.Message}";
					Refresh();
				});
			}
		});
	}

	private static async Task<T> Quietly<T>(Task<T> task, T fallback) {
		try {
			return await task;
		}
		catch (Exception exception) when (exception is not OperationCanceledException) {
			Tempo.Core.Log.Write($"Track page: {exception.Message}");
			return fallback;
		}
	}

	protected override bool OnPagePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Right || _track is not { } track || y >= ((BannerHeight + ActionsHeight) * Scale) - Scroll) return false;

		ContextMenus.Entity(this, x, y, track.Track);
		return true;
	}

	private void ToggleSave() {
		if (Uri is not { } uri) return;

		bool saved = _saved = !_saved;
		Refresh();

		SavedItems.Set(uri, saved, () => {
			if (Uri != uri) return;

			_saved = !saved;
			Refresh();
		});
	}

	private void PlayPopular(int index) {
		if (_artist is not { } artist || index < 0 || index >= artist.TopTracks.Length) return;

		_selected = index;
		Player.PlayContext(artist.Uri, artist.TopTracks[index].Track.Uri, []);
		Refresh();
	}

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		float scale = Scale;
		_kit.Begin();
		_artists.Begin();

		if (_track is not { } track) {
			painter.Text(painter.GetUi(14f), _status ?? string.Empty, _kit.Left, top + _kit.Left, 32f * scale, Theme.DescriptionForeground);
			_kit.End();
			_artists.End();
			return 0f;
		}

		float y = PaintHeader(painter, track, top, scale);
		y = PaintActions(y, scale);
		y = PaintLyricsAndArtist(painter, track, y, scale);

		if (_artist is { } artist) {
			if (_popular.Length > 0) {
				y = _kit.Title(painter, _popularTitle, null, y);
				y = _kit.Tracks(_popular, y, Play, _selected, Select, extraAt: 0.6f) + (24f * scale);
			}

			y = _kit.Cards(painter, _releasesTitle, null, artist.Releases, y, static entity => entity.Subtitle);
		}

		_kit.End();
		_artists.End();
		return y + (48f * scale);
	}

	private (string? Image, float Top, float Width, float Height, float Full) _banner;

	private Action<IPainter, float, float> DrawBanner => field ??= (target, ox, oy) => {
		(string? image, float top, float width, float height, float full) = _banner;

		if (_header.Draw(target, image, ox, oy + top, width, full)) return;

		target.FillRectangle(ox, oy + top, width, full, Theme.Accent.WithAlpha(0.12f));
		target.FillRectangle(ox, oy + top, width, height, Theme.Accent.WithAlpha(0.14f));
	};

	private float PaintHeader(Canvas painter, TrackPage track, float top, float scale) {
		float height = BannerHeight * scale;

		_banner = (track.CoverUrl, top, Wide, height, height + (ActionsHeight * scale));
		painter.Custom(DrawBanner);

		float cover = CoverSize * scale;
		float coverX = _kit.Left;
		float coverY = top + height - cover - _kit.Left;
		painter.Image(track.CoverUrl, coverX, coverY, cover, cover, 6f * scale);

		float textX = coverX + cover + _kit.Left;
		float textWidth = Wide - _kit.Left - textX;
		painter.Text(painter.GetUi(13f), "Song", textX, coverY + (cover * 0.18f), 20f * scale, Theme.Foreground);

		ITextFont title = PageKit.TitleFont(painter, track.Track.Name, textWidth, PageKit.BannerTitle);
		painter.PushClip(textX, top, textWidth, height);
		painter.Text(title, track.Track.Name, textX, coverY + (cover * 0.18f) + (22f * scale), title.GetLineHeight(), Theme.Foreground);
		painter.PopClip();

		float line = 24f * scale;
		float metaY = coverY + cover - line;
		float right = Wide - _kit.Left;
		float x = textX;
		ITextFont strong = painter.GetUi(14f, strong: true);
		ITextFont meta = painter.GetUi(14f);
		string[] names = track.Track.ArtistNames;
		string[] uris = track.Track.ArtistUris;

		if (track.ArtistImageUrl is not null) {
			painter.Image(track.ArtistImageUrl, x, metaY, line, line, line / 2f);
			x += line + (6f * scale);
		}

		bool clipped = false;

		for (int i = 0; i < names.Length && !clipped; i++) {
			if (i > 0) clipped = !Separator(painter, meta, ", ", ref x, metaY, line, right);

			if (!clipped) clipped = !HeaderLink(strong, names[i], i < uris.Length ? uris[i] : null, ref x, metaY, line, right, true);
		}

		foreach (string part in _details) {
			if (clipped) break;

			if (part.Length == 0) continue;

			clipped = !Separator(painter, meta, " • ", ref x, metaY, line, right);

			if (clipped) break;

			if (ReferenceEquals(part, track.AlbumName)) clipped = !HeaderLink(meta, part, track.Track.AlbumUri, ref x, metaY, line, right, false);
			else clipped = !Separator(painter, meta, part, ref x, metaY, line, right);
		}

		return top + height;
	}

	private static bool Separator(Canvas painter, ITextFont font, string text, ref float x, float y, float height, float right) {
		float width = font.Measure(text);

		if (x + width > right) return false;

		painter.Text(font, text, x, y, height, Theme.Foreground);
		x += width;
		return true;
	}

	private bool HeaderLink(ITextFont font, string text, string? uri, ref float x, float y, float height, float right, bool strong) {
		if (x + font.Measure(text) > right) return false;

		if (!Navigator.CanOpen(uri)) return Separator(Canvas, font, text, ref x, y, height, right);

		x += _kit.EntityLink(text, uri!, x, y, height, strong);
		return true;
	}

	private Action<int> Play => field ??= PlayPopular;

	private Action<int> Select => field ??= index => {
		_selected = index;
		Refresh();
	};

	private Func<string> PlayIcon => field ??= () => _track is { } track && Playback.IsPlaying(track.Track.Uri) ? "pause" : "play";

	private Action Toggle => field ??= () => {
		if (_track is { } track) Playback.Toggle(track.Track);
	};

	private Action Save => field ??= ToggleSave;

	private Action ExpandLyrics => field ??= () => {
		_lyricsExpanded = !_lyricsExpanded;
		Refresh();
	};

	private (float X, float Y) _more;

	private Action OpenMenu => field ??= () => {
		if (_track is { } track) ContextMenus.Entity(this, _more.X, _more.Y, track.Track);
	};

	private float PaintActions(float y, float scale) {
		float size = PlaySize * scale;
		float x = _kit.Left;
		float top = y + (((ActionsHeight * scale) - size) / 2f);
		float centre = top + (size / 2f);
		float glyph = 40f * scale;

		_kit.PlayButton(PlayIcon, Toggle, x, top, size);

		float saveX = x + size + (16f * scale);
		GlyphButton save = _kit.Glyph(_saved ? "saved" : "add-circle", Save, saveX, centre - (glyph / 2f), glyph, 30f);
		save.Active = _saved;
		save.Tip = _saved ? "Remove from Liked Songs" : "Save to Liked Songs";

		float moreX = saveX + glyph + (8f * scale);
		_more = (moreX + (glyph / 2f), centre);
		_kit.Glyph("more", OpenMenu, moreX, centre - (glyph / 2f), glyph);

		return y + (ActionsHeight * scale);
	}

	private float PaintLyricsAndArtist(Canvas painter, TrackPage track, float y, float scale) {
		float left = _kit.Left;
		float lyricsWidth = MathF.Max(0f, (Wide * 0.55f) - left);
		float startY = y;
		float lyricsY = y;

		if (_lyrics is { Lines.Length: > 0 } lyrics) {
			painter.Text(painter.GetUi(24f, strong: true), "Lyrics", left, lyricsY, 36f * scale, Theme.Foreground);
			lyricsY += 48f * scale;

			ITextFont font = painter.GetUi(14f);
			int count = _lyricsExpanded ? lyrics.Lines.Length : Math.Min(LyricPreview, lyrics.Lines.Length);
			painter.PushClip(left, lyricsY, lyricsWidth, count * 22f * scale);

			for (int i = 0; i < count; i++) painter.Text(font, lyrics.Lines[i].Words, left, lyricsY + (i * 22f * scale), 22f * scale, Theme.DescriptionForeground);

			painter.PopClip();
			lyricsY += (count * 22f * scale) + (8f * scale);

			if (lyrics.Lines.Length > LyricPreview) {
				_kit.Link(_lyricsExpanded ? "Show less" : "...Show more", ExpandLyrics, left, lyricsY, 24f * scale);
				lyricsY += 32f * scale;
			}
		}

		float artistY = startY;

		if (track.Track.ArtistUris.Length > 0) {
			float cardX = _lyrics is { Lines.Length: > 0 } ? Wide * 0.58f : left;
			float cardWidth = MathF.Min(Wide - cardX - left, 420f * scale);
			float rowHeight = 88f * scale;

			for (int i = 0; i < track.Track.ArtistUris.Length; i++) {
				ArtistTile tile = _artists.Take();
				tile.Artist = _artistEntities[i];
				tile.SetBounds(cardX, artistY, cardWidth, rowHeight);
				artistY += rowHeight + (8f * scale);
			}
		}

		return MathF.Max(lyricsY, artistY) + (24f * scale);
	}
}
