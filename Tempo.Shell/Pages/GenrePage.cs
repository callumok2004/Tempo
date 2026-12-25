using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Core;
using Tempo.Theming;

namespace Tempo.Shell.Pages;

public sealed class GenrePage : ScrollPage
{
	private const float HeaderHeight = 220f;
	private const float LinkHeight = 36f;

	private readonly PageKit _kit;
	private readonly HeaderImage _header;
	private readonly Action<Entity> _open;
	private readonly List<BrowseSection> _sections = [];

	private BrowsePage? _page;
	private int _next;
	private bool _loadingMore;
	private string? _status;
	private CancellationTokenSource? _load;

	public GenrePage(Action<Entity> open) {
		_open = open;
		_kit = new PageKit(this, open);
		_header = new HeaderImage(this);
	}

	public string? Uri { get; private set; }

	public void Open(string uri) {
		if (uri == Uri && _status is null) return;

		Uri = uri;
		_page = null;
		_sections.Clear();
		_next = 0;
		_loadingMore = false;
		_status = "Loading...";
		ScrollToTop();

		CancellationTokenSource load = new();
		_load?.Cancel();
		_load = load;

		Fetch(uri, 0, load, exception => {
			_status = $"Couldn't load this page: {exception.Message}";
			Refresh();
		});
	}

	private void LoadMore() {
		if (_loadingMore || _next <= 0 || Uri is not { } uri || _load is not { } load) return;

		_loadingMore = true;

		Fetch(uri, _next, load, exception => {
			_loadingMore = false;
			Log.Write($"Genre page failed to load more: {exception.Message}");
		});
	}

	private void Fetch(string uri, int offset, CancellationTokenSource load, Action<Exception> failed) => _ = Task.Run(async () => {
		try {
			BrowsePage page = await Catalog.GetBrowsePageAsync(uri, offset, load.Token);

			Host.Post(() => {
				if (load.IsCancellationRequested) return;

				_page ??= page;
				_sections.AddRange(page.Sections);
				_next = page.NextOffset > offset ? page.NextOffset : 0;
				_loadingMore = false;
				_status = _sections.Count == 0 && _next == 0 ? "Nothing here." : null;
				Refresh();
			});
		}
		catch (OperationCanceledException) when (load.IsCancellationRequested) {
		}
		catch (Exception exception) {
			Host.Post(() => {
				if (!load.IsCancellationRequested) failed(exception);
			});
		}
	});

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		float scale = Scale;
		float y = top + (24f * scale);

		_kit.Begin();

		if (_page is { Title.Length: > 0 } page) y = PaintHeader(painter, page, top, scale);

		if (_status is not null) painter.Text(painter.GetUi(14f), _status, _kit.Left, y, 24f * scale, Theme.DescriptionForeground);

		foreach (BrowseSection section in _sections) {
			y = section.Kind switch {
				BrowseSectionKind.Links => _kit.Pills(section.Items, y, LinkHeight * scale, _open) + (24f * scale),
				BrowseSectionKind.Grid => Grid(painter, section, y, scale),
				_ => _kit.Cards(painter, section.Title, section.Subtitle, section.Items, y, MainView.Describe, section.Total, section.MoreUri is { } uri ? () => new ShelfRequest(section.Title, cancellation => Catalog.GetBrowseSectionAsync(uri, cancellation), MainView.Describe) : null),
			};
		}

		_kit.End();

		if (y < Tall * 2f) LoadMore();

		return y + (48f * scale);
	}

	private float PaintHeader(Canvas painter, BrowsePage page, float top, float scale) {
		float height = HeaderHeight * scale;
		float wide = Wide;
		Color tint = page.Tint ?? Theme.Accent;
		string? image = page.ImageUrl;

		painter.Custom((target, ox, oy) => {
			if (!_header.Draw(target, image, ox, oy + top, wide, height)) target.FillRectangle(ox, oy + top, wide, height, tint.WithAlpha(0.45f));
		});

		float bottom = top + height - (24f * scale);

		if (page.Subtitle is { } subtitle) {
			bottom -= 24f * scale;
			painter.Text(painter.GetUi(14f), subtitle, _kit.Left, bottom, 24f * scale, Theme.Foreground);
		}

		ITextFont title = PageKit.TitleFont(painter, page.Title, _kit.Width, [96f, 72f, 56f, 44f, 32f]);
		painter.Text(title, page.Title, _kit.Left, bottom - title.GetLineHeight(), title.GetLineHeight(), Theme.Foreground);
		return top + height + (24f * scale);
	}

	private float Grid(Canvas painter, BrowseSection section, float y, float scale) {
		float titleTop = y;

		if (section.Title.Length > 0) y = _kit.Title(painter, section.Title, section.Subtitle, y);

		if (section.MoreUri is { } uri && section.Total > section.Items.Length) {
			_kit.Link("Show all", () => _open(new Entity(EntityKind.Genre, uri, section.Title, string.Empty, null, TimeSpan.Zero)), Wide - _kit.Left, titleTop, 36f * scale, alignRight: true);
			y = MathF.Max(y, titleTop + (36f * scale));
		}

		return _kit.Grid(section.Items, y, section.Items.Length, MainView.Describe) + (24f * scale);
	}
}
