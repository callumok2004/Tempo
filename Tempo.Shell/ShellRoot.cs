using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell;

public sealed class ShellRoot : Panel, IWindowChrome
{
	private readonly TopBar _top;
	private readonly SettingsPage _settings = new() { Visible = false };
	private readonly JamPage _jam = new() { Visible = false };
	private readonly CollectionPage _collection = new() { Visible = false };
	private readonly ArtistView _artist;
	private readonly LyricsView _lyrics = new() { Visible = false };
	private readonly ProfileView _profile;
	private readonly TrackView _trackView;
	private readonly NextSongCard _next = new();
	private readonly SearchPage _search;
	private readonly ShelfPage _shelf;
	private readonly GenrePage _genre;
	private readonly Stack<Route> _back = [];
	private readonly Stack<Route> _forward = [];
	private Route _route = new(RouteKind.Home, null);

	private enum RouteKind : byte
	{
		Home,
		Search,
		Settings,
		Collection,
		Artist,
		Lyrics,
		Profile,
		Track,
		Jam,
		Shelf,
		Genre,
	}

	private sealed record Route(RouteKind Kind, string? Argument, ShelfRequest? Shelf = null);

	private enum Splitter : byte
	{
		None,
		Library,
		Right,
	}

	private const float MinLibrary = 200f;
	private const float MaxLibrary = 480f;
	private const float MinRight = 280f;
	private const float MaxRight = 520f;

	private float _libraryWidth = Layout.Get("library", Lucid.LibraryWidth);
	private float _rightWidth = Layout.Get("right", Lucid.RightSidebarWidth);
	private Splitter _dragging;
	private float _dragOrigin;
	private float _dragStart;

	private Splitter SplitterAt(float x, float y) {
		if (y < _library.Y || y > _library.Y + _library.Tall) return Splitter.None;

		float slop = 4f * Scale;

		if (x >= _library.X + _library.Wide - slop && x <= _main.X + slop) return Splitter.Library;

		if (_right.Wide > 0f && x >= _main.X + _main.Wide - slop && x <= _right.X + slop) return Splitter.Right;

		return Splitter.None;
	}

	public override void OnCursorMoved(float x, float y) {
		if (_dragging != Splitter.None) {
			float delta = (x - _dragOrigin) / Scale;

			if (_dragging == Splitter.Library) _libraryWidth = Math.Clamp(_dragStart + delta, MinLibrary, MaxLibrary);
			else _rightWidth = Math.Clamp(_dragStart - delta, MinRight, MaxRight);

			InvalidateLayout();
			Repaint();
			return;
		}

		Cursor = SplitterAt(x, y) != Splitter.None ? CursorCode.SizeWestEast : CursorCode.Arrow;
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		Splitter splitter = button == MouseButton.Left ? SplitterAt(x, y) : Splitter.None;

		if (splitter == Splitter.None) return false;

		_dragging = splitter;
		_dragOrigin = x;
		_dragStart = splitter == Splitter.Library ? _libraryWidth : _rightWidth;
		Ui?.SetMouseCapture(this);
		return true;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (_dragging == Splitter.None) return false;

		_dragging = Splitter.None;
		Ui?.SetMouseCapture(null);
		Layout.Set("library", _libraryWidth);
		Layout.Set("right", _rightWidth);
		return true;
	}

	private readonly LibraryPanel _library = new();
	private readonly MainView _main = new();
	private readonly RightSidebar _right = new();
	private readonly PlayerBar _player;
	private readonly SearchDropdown _dropdown;
	private readonly NowPlayingLook _look;
	private readonly Tempo.Core.Native.ProcessTree _processes = new();
	private readonly ProcessExplorer _explorer;
	private readonly Timer _sampler;
	private readonly VoiceOverlay _voice = new();
	private readonly VoiceActions _voiceActions;

	public ShellRoot() {
		_explorer = new ProcessExplorer(_processes);
		Host.OnMediaKey(key => {
			switch (key) {
				case 0xAD: _player!.ToggleMute(); break;
				case 0xAE: PlayerBar.StepVolume(-1); break;
				case 0xAF: PlayerBar.StepVolume(1); break;
				case 0xB0: Player.Next(); break;
				case 0xB1: Player.Previous(); break;
				case 0xB2: Player.Stop(); break;
				case 0xB3: Player.TogglePause(); break;
				case 0xA6: GoBack(); break;
				case 0xA7: GoForward(); break;
			}
		});
		_player = new PlayerBar(_right.ToggleQueue, ToggleLyrics);
		_top = new TopBar(() => Navigate(new Route(RouteKind.Settings, null)), GoBack, GoForward, () => Navigate(new Route(RouteKind.Home, null)), _explorer.Toggle);
		_sampler = new Timer(_ => {
			Tempo.Core.Native.ResourceUsage usage = _processes.Sample();

			Host.Post(() => {
				_top.Meter.Usage = usage;

				if (_explorer.IsOpen) {
					_explorer.Refresh();
					_explorer.Repaint();
				}
			});
		}, null, TimeSpan.Zero, TimeSpan.FromSeconds(2));
		AddChild(_top);
		AddChild(_library);
		AddChild(_main);
		AddChild(_settings);
		AddChild(_jam);
		AddChild(_collection);
		_artist = new ArtistView(OpenEntity) { Visible = false };
		AddChild(_artist);
		AddChild(_lyrics);
		_profile = new ProfileView(OpenEntity) { Visible = false };
		AddChild(_profile);
		_trackView = new TrackView(OpenEntity) { Visible = false };
		AddChild(_trackView);
		AddChild(_next);
		_search = new SearchPage(OpenEntity) { Visible = false };
		AddChild(_search);
		_shelf = new ShelfPage(OpenEntity) { Visible = false };
		AddChild(_shelf);
		_genre = new GenrePage(OpenEntity) { Visible = false };
		AddChild(_genre);

		foreach (ScrollPage page in (ReadOnlySpan<ScrollPage>)[_main, _artist, _profile, _trackView, _search, _shelf, _genre]) page.ShowAll = request => Navigate(new Route(RouteKind.Shelf, null, request));

		AddChild(_right);
		AddChild(_player);
		AddChild(_voice);
		_voiceActions = new VoiceActions(_voice.Report) {
			OpenQueue = _right.ShowQueue,
			OpenLyrics = () => Navigate(new Route(RouteKind.Lyrics, null)),
			OpenHome = () => Navigate(new Route(RouteKind.Home, null)),
			OpenSettings = () => Navigate(new Route(RouteKind.Settings, null)),
			Search = query => Navigate(new Route(RouteKind.Search, query)),
			Open = OpenEntity,
		};

		_dropdown = new SearchDropdown(_top.Search, query => Navigate(new Route(RouteKind.Search, query)), OpenEntity);
		_library.Opened = item => {
			if (item.Kind == Tempo.Common.Spotify.LibraryKind.Artist) Navigate(new Route(RouteKind.Artist, item.Uri));
			else if (item.Kind != Tempo.Common.Spotify.LibraryKind.Folder) Navigate(new Route(RouteKind.Collection, item.Uri));
		};
		_look = new NowPlayingLook(this);
		Renders.Restored += () => {
			Images.Reset();
			_look.Reset();
			_voice.Reset();
		};
		Theme.Changed += Repaint;
		_top.Search.FocusGained = _dropdown.Open;
		_main.Opened = OpenEntity;
		ContextMenus.OpenJam = () => Navigate(new Route(RouteKind.Jam, null));
		Navigator.Open = uri => Navigate(new Route(uri.StartsWith("spotify:artist:", StringComparison.Ordinal) ? RouteKind.Artist : uri.StartsWith("spotify:track:", StringComparison.Ordinal) ? RouteKind.Track : uri.StartsWith("spotify:user:", StringComparison.Ordinal) && !uri.Contains(":collection", StringComparison.Ordinal) && !uri.Contains(":playlist:", StringComparison.Ordinal) ? RouteKind.Profile : RouteKind.Collection, uri));

		if (Layout.GetText("route") is { } saved && saved.IndexOf('\t') is var tab and > 0 && Enum.TryParse(saved[..tab], out RouteKind kind) && kind is not (RouteKind.Home or RouteKind.Shelf)) {
			string argument = saved[(tab + 1)..];

			if (kind is RouteKind.Settings or RouteKind.Jam || argument.Length > 0) Show(new Route(kind, kind is RouteKind.Settings or RouteKind.Jam ? null : argument));
		}
	}

	private void OpenEntity(Tempo.Common.Spotify.Entity entity) {
		switch (entity.Kind) {
			case Tempo.Common.Spotify.EntityKind.Album:
			case Tempo.Common.Spotify.EntityKind.Playlist:
				Navigate(new Route(RouteKind.Collection, entity.Uri));
				break;
			case Tempo.Common.Spotify.EntityKind.Artist:
				Navigate(new Route(RouteKind.Artist, entity.Uri));
				break;
			case Tempo.Common.Spotify.EntityKind.Profile:
				Navigate(new Route(RouteKind.Profile, entity.Uri));
				break;
			case Tempo.Common.Spotify.EntityKind.Track:
				Navigate(new Route(RouteKind.Track, entity.Uri));
				break;
			case Tempo.Common.Spotify.EntityKind.Query:
				Navigate(new Route(RouteKind.Search, entity.Name));
				break;
			case Tempo.Common.Spotify.EntityKind.Genre:
				Navigate(new Route(RouteKind.Genre, entity.Uri));
				break;
			default:
				Playback.Toggle(entity);
				break;
		}
	}

	private void Navigate(Route route) {
		if (route == _route) {
			if (route.Kind == RouteKind.Home) _main.Reload();

			return;
		}

		_back.Push(_route);
		_forward.Clear();
		Show(route);
	}

	private void ToggleLyrics() {
		if (_route.Kind == RouteKind.Lyrics) GoBack();
		else Navigate(new Route(RouteKind.Lyrics, null));
	}

	private void GoBack() {
		if (_back.Count == 0) return;

		_forward.Push(_route);
		Show(_back.Pop());
	}

	private void GoForward() {
		if (_forward.Count == 0) return;

		_back.Push(_route);
		Show(_forward.Pop());
	}

	private void Show(Route route) {
		_route = route;
		Layout.SetText("route", $"{route.Kind}\t{route.Argument}");
		_settings.Visible = route.Kind == RouteKind.Settings;
		_jam.Visible = route.Kind == RouteKind.Jam;
		_collection.Visible = route.Kind == RouteKind.Collection;
		_artist.Visible = route.Kind == RouteKind.Artist;
		_lyrics.Visible = route.Kind == RouteKind.Lyrics;
		_profile.Visible = route.Kind == RouteKind.Profile;
		_trackView.Visible = route.Kind == RouteKind.Track;
		_main.Visible = route.Kind == RouteKind.Home;
		_search.Visible = route.Kind == RouteKind.Search;
		_shelf.Visible = route.Kind == RouteKind.Shelf;
		_genre.Visible = route.Kind == RouteKind.Genre;

		switch (route.Kind) {
			case RouteKind.Home:
				_main.Reload();
				break;
			case RouteKind.Settings:
				_settings.Activate();
				break;
			case RouteKind.Search:
				_search.Search(route.Argument ?? string.Empty);
				break;
			case RouteKind.Collection:
				_collection.Open(route.Argument!);
				break;
			case RouteKind.Lyrics:
				_lyrics.Activate();
				break;
			case RouteKind.Jam:
				_jam.Activate();
				break;
			case RouteKind.Profile:
				_profile.Open(route.Argument!);
				break;
			case RouteKind.Track:
				_trackView.Open(route.Argument!);
				break;
			case RouteKind.Artist:
				_artist.Open(route.Argument!);
				break;
			case RouteKind.Shelf:
				_shelf.Open(route.Shelf!);
				break;
			case RouteKind.Genre:
				_genre.Open(route.Argument!);
				break;
		}

		_top.SetHistory(_back.Count > 0, _forward.Count > 0);
		InvalidateLayout();
		Repaint();
	}

	public override void PaintBackground(IPainter painter) {
		if (_look.Backdrop is { } backdrop) {
			float fill = MathF.Max(Wide / MathF.Max(1f, backdrop.GetWidth()), Tall / MathF.Max(1f, backdrop.GetHeight()));
			float width = backdrop.GetWidth() * fill;
			float height = backdrop.GetHeight() * fill;
			painter.PushClip(ScreenX, ScreenY, Wide, Tall);
			painter.DrawImage(backdrop, ScreenX + ((Wide - width) / 2f), ScreenY + ((Tall - height) / 2f), width, height, false);
			painter.PopClip();
		}
		else painter.FillRectangle(ScreenX, ScreenY, Wide, Tall, Theme.WindowBackground);
	}

	public void PlayerChanged() {
		_look.TrackChanged(Player.GetTrack()?.CoverUrl);
		_right.TrackChanged();
		_lyrics.TrackChanged();
		_next.Visible = _next.Next is not null;
		_next.Repaint();
		_top.Repaint();
		_player.Repaint();
		_main.Repaint();
		_collection.Repaint();
		_artist.Repaint();
		_trackView.Repaint();
		_profile.Repaint();
		_search.Repaint();
		_shelf.Repaint();
		_genre.Repaint();

		if (_settings.Visible) _settings.Refresh();
	}

	public void PositionChanged() => _player.PositionChanged();

	public void VolumeChanged() => _player.VolumeChanged();

	public void VoiceChanged() {
		_voice.Refresh(Voice.GetState(), Voice.GetHeard());

		if (_settings.Visible) _settings.Refresh();
	}

	public void Voiced(Tempo.Common.Voice.VoiceCommand command) => _voiceActions.Run(command);

	public void SessionChanged() {
		_top.Account.Load();
		_library.SessionChanged();
		_main.Load();
		_main.Repaint();
		_player.Repaint();
	}

	public WindowHit HitTest(float x, float y) => _top.HitTest(x - _top.X, y - _top.Y);

	public void SetMaximized(bool maximized) => _top.Maximized = maximized;

	public override void PerformLayout() {
		_look.Resized((int)MathF.Ceiling(Wide), (int)MathF.Ceiling(Tall));

		float scale = Scale;
		float gap = Lucid.Gap * scale;
		float top = Lucid.TopBarHeight * scale;
		float player = Lucid.PlayerHeight * scale;

		_top.SetBounds(0f, 0f, Wide, top);
		_player.SetBounds(gap, Tall - gap - player, Wide - (2f * gap), player);

		float contentTop = top;
		float contentBottom = _player.Y - gap;
		float height = MathF.Max(0f, contentBottom - contentTop);
		float library = _libraryWidth * scale;
		float right = _rightWidth * scale;

		bool showRight = Wide >= 900f * scale;

		_library.SetBounds(gap, contentTop, library, height);

		float mainLeft = _library.X + library + gap;
		float mainRight = showRight ? Wide - gap - right - gap : Wide - gap;

		_main.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);
		_settings.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);
		_jam.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);
		_collection.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);
		_artist.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);
		_lyrics.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);
		_profile.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);
		_trackView.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);
		_search.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);
		_shelf.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);
		_genre.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);

		_right.SetBounds(Wide - gap - right, contentTop, showRight ? right : 0f, height);

		float voiceWidth = MathF.Min(VoiceOverlay.Width * scale, Wide);
		float voiceHeight = MathF.Min(VoiceOverlay.Height * scale, height);
		_voice.SetBounds((Wide - voiceWidth) / 2f, contentBottom - voiceHeight, voiceWidth, voiceHeight);

		float cardHeight = NextSongCard.Height * scale;
		float cardWidth = MathF.Min(NextSongCard.MaxWidth * scale, _player.Wide);
		_next.SetBounds(_player.X, _player.Y - (gap / 2f) - cardHeight, cardWidth, cardHeight);
	}
}
