using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell;

public sealed class ShellRoot : Panel, IWindowChrome
{
	private readonly TopBar _top;
	private readonly SettingsPage _settings = new() { Visible = false };
	private readonly CollectionPage _collection = new() { Visible = false };
	private readonly SearchPage _search;
	private readonly Stack<Route> _back = [];
	private readonly Stack<Route> _forward = [];
	private Route _route = new(RouteKind.Home, null);

	private enum RouteKind : byte
	{
		Home,
		Search,
		Settings,
		Collection,
	}

	private sealed record Route(RouteKind Kind, string? Argument);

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

	public ShellRoot() {
		_explorer = new ProcessExplorer(_processes);
		_player = new PlayerBar(_right.ToggleQueue);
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
		AddChild(_collection);
		_search = new SearchPage(OpenEntity) { Visible = false };
		AddChild(_search);
		AddChild(_right);
		AddChild(_player);

		_dropdown = new SearchDropdown(_top.Search, query => Navigate(new Route(RouteKind.Search, query)), OpenEntity);
		_library.Opened = item => {
			if (item.Kind != Tempo.Common.Spotify.LibraryKind.Folder && item.Kind != Tempo.Common.Spotify.LibraryKind.Artist) Navigate(new Route(RouteKind.Collection, item.Uri));
		};
		_look = new NowPlayingLook(this);
		Theme.Changed += Repaint;
		_top.Search.FocusGained = _dropdown.Open;
	}

	private void OpenEntity(Tempo.Common.Spotify.Entity entity) {
		switch (entity.Kind) {
			case Tempo.Common.Spotify.EntityKind.Album:
			case Tempo.Common.Spotify.EntityKind.Playlist:
				Navigate(new Route(RouteKind.Collection, entity.Uri));
				break;
			case Tempo.Common.Spotify.EntityKind.Query:
				Navigate(new Route(RouteKind.Search, entity.Name));
				break;
			default:
				Playback.Toggle(entity);
				break;
		}
	}

	private void Navigate(Route route) {
		if (route == _route) return;

		_back.Push(_route);
		_forward.Clear();
		Show(route);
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
		_settings.Visible = route.Kind == RouteKind.Settings;
		_collection.Visible = route.Kind == RouteKind.Collection;
		_main.Visible = route.Kind == RouteKind.Home;
		_search.Visible = route.Kind == RouteKind.Search;

		switch (route.Kind) {
			case RouteKind.Search:
				_search.Search(route.Argument ?? string.Empty);
				break;
			case RouteKind.Collection:
				_collection.Open(route.Argument!);
				break;
		}

		_top.SetHistory(_back.Count > 0, _forward.Count > 0);
		InvalidateLayout();
		Repaint();
	}

	public override void PaintBackground(IPainter painter) {
		if (_look.Backdrop is { } backdrop) painter.DrawImage(backdrop, ScreenX, ScreenY, Wide, Tall, false);
		else painter.FillRectangle(ScreenX, ScreenY, Wide, Tall, Theme.WindowBackground);
	}

	public void PlayerChanged() {
		_look.TrackChanged(Player.GetTrack()?.CoverUrl);
		_right.TrackChanged();
		_player.Repaint();
		_main.Repaint();
		_collection.Repaint();
		_search.Repaint();
	}

	public void SessionChanged() => _player.Repaint();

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
		_collection.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);
		_search.SetBounds(mainLeft, contentTop, MathF.Max(0f, mainRight - mainLeft), height);

		_right.SetBounds(Wide - gap - right, contentTop, showRight ? right : 0f, height);
	}
}
