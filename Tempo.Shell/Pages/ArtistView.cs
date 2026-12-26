using System.Globalization;

using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Pages;

public sealed class ArtistView : ScrollPage
{
	private const float BannerHeight = 340f;
	private const float ActionsHeight = 104f;
	private const float PlaySize = 56f;
	private const int CollapsedTracks = 5;

	private readonly PageKit _kit;

	private ArtistPage? _artist;
	private TrackItem[] _top = [];
	private string _about = string.Empty;
	private string _listeners = string.Empty;
	private string _followers = string.Empty;
	private readonly TextWrap _aboutLines = new();
	private CancellationTokenSource? _load;
	private string? _status;
	private int _selected = -1;
	private bool _expanded;
	private bool _following;
	private int _filter = -1;

	public ArtistView(Action<Entity> open) => _kit = new PageKit(this, open);

	public string? Uri { get; private set; }

	public void Open(string uri) {
		if (uri == Uri && _status is null) return;

		Uri = uri;
		_artist = null;
		_top = [];
		_status = "Loading...";
		_selected = -1;
		_expanded = false;
		_filter = -1;
		ScrollToTop();

		CancellationTokenSource load = new();
		Interlocked.Exchange(ref _load, load)?.Cancel();

		_ = Task.Run(async () => {
			try {
				ArtistPage artist = await Catalog.GetArtistAsync(uri, load.Token);
				bool following = false;

				try {
					following = (await Catalog.AreSavedAsync([uri], load.Token)) is [true];
				}
				catch (Exception exception) when (exception is not OperationCanceledException) {
				}

				string about = artist.Biography is { Length: > 0 } biography ? StripTags(biography) : string.Empty;
				TrackItem[] top = [.. artist.TopTracks.Select((track, index) => new TrackItem(track.Track.Uri, track.Track.Name, track.Track.ImageUrl, [], [], string.Empty, null, null, track.PlayCount > 0 ? track.PlayCount.ToString("N0", CultureInfo.InvariantCulture) : null, track.Track.Duration, true, track.Explicit, index + 1))];

				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_artist = artist;
					_about = about;
					_listeners = $"{artist.MonthlyListeners.ToString("N0", CultureInfo.InvariantCulture)} monthly listeners";
					_followers = $"{artist.Followers.ToString("N0", CultureInfo.InvariantCulture)} followers";
					_top = top;
					_following = following;
					_status = null;
					Refresh();
				});
			}
			catch (OperationCanceledException) when (load.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_status = $"Couldn't load this artist: {exception.Message}";
					Refresh();
				});
			}
		});
	}

	protected override bool OnPagePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Right || Uri is null || y >= ((BannerHeight + ActionsHeight) * Scale) - Scroll) return false;

		ContextMenus.Collection(this, x, y, Uri, true);
		return true;
	}

	private bool IsPlayingHere() => Uri is { } uri && Playback.IsContext(uri);

	private void PlayTrack(int index) {
		if (_artist is not { } artist || Uri is null || index < 0 || index >= artist.TopTracks.Length) return;

		_selected = index;
		Player.PlayContext(Uri, artist.TopTracks[index].Track.Uri, []);
		Refresh();
	}

	private void TogglePlay() {
		if (IsPlayingHere() && Player.GetState() is PlaybackState.Playing or PlaybackState.Paused) Player.TogglePause();
		else PlayTrack(0);
	}

	private void ToggleFollow() {
		if (Uri is not { } uri) return;

		bool following = _following = !_following;
		Refresh();

		SavedItems.Set(uri, following, () => {
			if (Uri != uri) return;

			_following = !following;
			Refresh();
		});
	}

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		float scale = Scale;
		_kit.Begin();

		if (_artist is not { } artist) {
			painter.Text(painter.GetUi(14f), _status ?? string.Empty, _kit.Left, top + _kit.Left, 32f * scale, Theme.DescriptionForeground);
			_kit.End();
			return 0f;
		}

		float y = PaintHeader(painter, artist, top, scale);
		y = PaintActions(y, scale);
		y = PaintPopular(painter, y, scale);
		y = PaintDiscography(painter, artist, y, scale);
		y = _kit.Cards(painter, "Fans also like", null, artist.RelatedArtists, y);
		y = _kit.Cards(painter, "Appears On", null, artist.AppearsOn, y);
		y = _kit.Cards(painter, "Discovered On", null, artist.DiscoveredOn, y);
		y = PaintAbout(painter, artist, y, scale);

		_kit.End();
		return y + (48f * scale);
	}

	private float PaintHeader(Canvas painter, ArtistPage artist, float top, float scale) {
		float height = BannerHeight * scale;

		if (artist.HeaderUrl is not null) {
			painter.Image(artist.HeaderUrl, 0f, top, Wide, height, 0f);
			painter.FillRectangle(0f, top + (height * 0.5f), Wide, height * 0.5f, new Color(0f, 0f, 0f, 0.35f));
		}
		else painter.FillRectangle(0f, top, Wide, height, Theme.Accent.WithAlpha(0.14f));

		float left = _kit.Left;
		float bottom = top + height - _kit.Left;

		if (artist.Verified) {
			painter.Icon("verified", left + (12f * scale), bottom - (118f * scale), 24f * scale, new Color(0.30f, 0.62f, 1f, 1f));
			painter.Text(painter.GetUi(14f), "Verified Artist", left + (32f * scale), bottom - (130f * scale), 24f * scale, Theme.Foreground);
		}

		ITextFont title = PageKit.TitleFont(painter, artist.Name, Wide - (_kit.Left * 2f), PageKit.BannerTitle);
		painter.Text(title, artist.Name, left, bottom - (36f * scale) - title.GetLineHeight(), title.GetLineHeight(), Theme.Foreground);

		if (artist.MonthlyListeners > 0) painter.Text(painter.GetUi(15f), _listeners, left, bottom - (28f * scale), 24f * scale, Theme.Foreground);

		return top + height;
	}

	private Action<int> Play => field ??= PlayTrack;

	private Action<int> Select => field ??= index => {
		_selected = index;
		Refresh();
	};

	private Func<string> PlayIcon => field ??= () => IsPlayingHere() && Player.GetState() == PlaybackState.Playing ? "pause" : "play";

	private Action Toggle => field ??= TogglePlay;

	private Action Follow => field ??= ToggleFollow;

	private Action Expand => field ??= () => {
		_expanded = !_expanded;
		Refresh();
	};

	private Action<int> ChooseFilter => field ??= index => {
		_filter = index;
		Refresh();
	};

	private (float X, float Y) _more;

	private Action OpenMenu => field ??= () => {
		if (Uri is { } uri) ContextMenus.Collection(this, _more.X, _more.Y, uri, true);
	};

	private (ArtistPage? Artist, string Label) _shelfFor = (null, string.Empty);
	private string _shelfTitle = string.Empty;

	private string ShelfTitle(ArtistPage artist, string label) {
		if (ReferenceEquals(_shelfFor.Artist, artist) && _shelfFor.Label == label) return _shelfTitle;

		_shelfFor = (artist, label);
		return _shelfTitle = $"{artist.Name} • {label}";
	}

	private float PaintActions(float y, float scale) {
		float size = PlaySize * scale;
		float x = _kit.Left;
		float top = y + (((ActionsHeight * scale) - size) / 2f);
		float centre = top + (size / 2f);
		float glyph = 40f * scale;

		_kit.PlayButton(PlayIcon, Toggle, x, top, size);
		_kit.Glyph("shuffle", static () => Player.SetShuffle(!Player.GetShuffle()), x + size + (12f * scale), centre - (glyph / 2f), glyph).ActiveSource = static () => Player.GetShuffle();

		float followX = x + size + (64f * scale);
		float followHeight = 32f * scale;
		float followWidth = _kit.Pill(_following ? "Following" : "Follow", Follow, followX, centre - (followHeight / 2f), followHeight, outline: true);
		float moreX = followX + followWidth + (12f * scale);
		_more = (moreX + (glyph / 2f), centre);
		_kit.Glyph("more", OpenMenu, moreX, centre - (glyph / 2f), glyph);

		return y + (ActionsHeight * scale);
	}

	private float PaintPopular(Canvas painter, float y, float scale) {
		if (_top.Length == 0) return y;

		y = _kit.Title(painter, "Popular", null, y);

		y = _kit.Tracks(_top, y, Play, _selected, Select, extraAt: 0.6f, count: _expanded ? 10 : CollapsedTracks);

		if (_top.Length > CollapsedTracks) {
			_kit.Link(_expanded ? "Show less" : "See more", Expand, _kit.Left + (16f * scale), y + (8f * scale), 32f * scale);
			y += 48f * scale;
		}

		return y + (16f * scale);
	}

	private float PaintDiscography(Canvas painter, ArtistPage artist, float y, float scale) {
		ReadOnlySpan<(string Label, Entity[] Items)> filters = [("Popular releases", artist.Releases), ("Albums", artist.Albums), ("Singles and EPs", artist.Singles), ("Compilations", artist.Compilations)];
		Entity[] shown = [];
		float x = _kit.Left;
		float height = 32f * scale;
		float titleTop = y;

		y = _kit.Title(painter, "Discography", null, y);

		for (int i = 0; i < filters.Length; i++) {
			if (filters[i].Items.Length == 0) continue;

			if (_filter == i || (shown.Length == 0 && _filter < 0)) {
				shown = filters[i].Items;
				_filter = i;
			}

			x += _kit.Choice(filters[i].Label, i, ChooseFilter, x, y, height, _filter == i) + (8f * scale);
		}

		if (shown.Length == 0) return titleTop;

		int perRow = _kit.PerRow(_kit.Width);

		if (shown.Length > perRow) _kit.ShowAll(ShelfTitle(artist, filters[_filter].Label), shown, Wide - _kit.Left, titleTop, 36f * scale);

		return _kit.Grid(shown, y + height + (16f * scale), perRow) + (24f * scale);
	}

	private float PaintAbout(Canvas painter, ArtistPage artist, float y, float scale) {
		if (artist.Biography is not { Length: > 0 } && artist.Followers == 0) return y;

		float left = _kit.Left;
		y = _kit.Title(painter, "About", null, y);

		float width = MathF.Min(_kit.Width, 720f * scale);
		float height = 360f * scale;
		painter.FillRoundedRectangle(left, y, width, height, 8f * scale, Theme.ListHoverBackground);

		if (artist.AvatarUrl is not null) painter.Image(artist.AvatarUrl, left, y, width, height * 0.6f, 8f * scale);

		float textY = y + (height * 0.6f) + (16f * scale);

		if (artist.Followers > 0) painter.Text(painter.GetUi(15f, strong: true), _followers, left + (24f * scale), textY, 24f * scale, Theme.Foreground);

		if (_about.Length > 0) {
			ITextFont body = painter.GetUi(14f);
			float lineY = textY + (28f * scale);

			foreach (ReadOnlyMemory<char> line in _aboutLines.Lines(body, _about, width - (48f * scale), 4)) {
				painter.Text(body, line, left + (24f * scale), lineY, 22f * scale, Theme.DescriptionForeground);
				lineY += 22f * scale;
			}
		}

		return y + height + (24f * scale);
	}

	private static string StripTags(string text) {
		System.Text.StringBuilder builder = new(text.Length);
		bool tag = false;

		foreach (char character in text) {
			if (character == '<') tag = true;
			else if (character == '>') tag = false;
			else if (!tag) builder.Append(character);
		}

		return System.Net.WebUtility.HtmlDecode(builder.ToString());
	}
}
