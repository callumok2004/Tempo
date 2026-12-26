using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Core;
using Tempo.Theming;

namespace Tempo.Shell.Pages;

public sealed class GenrePage : ScrollPage
{
	private const float BannerHeight = 220f;
	private const float LinkHeight = 36f;

	private readonly PageKit _kit;
	private readonly HeaderImage _header;
	private readonly Action<Entity> _open;
	private readonly List<BrowseSection> _sections = [];
	private readonly Dictionary<string, Action> _openers = [];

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
		_openers.Clear();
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
				BrowseSectionKind.Links => _kit.Pills(section.Items, y, LinkHeight * scale) + (24f * scale),
				BrowseSectionKind.Grid => Grid(painter, section, y, scale),
				_ => _kit.Cards(painter, section.Title, section.Subtitle, section.Items, y, MainView.Describe, section.Total, section.MoreUri, static (uri, cancellation) => Catalog.GetBrowseSectionAsync(uri, cancellation)),
			};
		}

		_kit.End();

		if (y < Tall * 2f) LoadMore();

		return y + (48f * scale);
	}

	private float PaintHeader(Canvas painter, BrowsePage page, float top, float scale) {
		float height = BannerHeight * scale;
		painter.Header(_header, page.ImageUrl, 0f, top, Wide, height, (page.Tint ?? Theme.Accent).WithAlpha(0.45f));

		float bottom = top + height - (24f * scale);

		if (page.Subtitle is { } subtitle) {
			bottom -= 24f * scale;
			painter.Text(painter.GetUi(14f), subtitle, _kit.Left, bottom, 24f * scale, Theme.Foreground);
		}

		ITextFont title = PageKit.TitleFont(painter, page.Title, _kit.Width, PageKit.BannerTitle);
		painter.Text(title, page.Title, _kit.Left, bottom - title.GetLineHeight(), title.GetLineHeight(), Theme.Foreground);
		return top + height + (24f * scale);
	}

	private Action Opener(BrowseSection section, string uri) {
		if (_openers.TryGetValue(uri, out Action? cached)) return cached;

		Entity genre = new(EntityKind.Genre, uri, section.Title, string.Empty, null, TimeSpan.Zero);
		return _openers[uri] = () => _open(genre);
	}

	private float Grid(Canvas painter, BrowseSection section, float y, float scale) {
		float titleTop = y;

		if (section.Title.Length > 0) y = _kit.Title(painter, section.Title, section.Subtitle, y);

		if (section.MoreUri is { } uri && section.Total > section.Items.Length) {
			_kit.Link("Show all", Opener(section, uri), Wide - _kit.Left, titleTop, 36f * scale, alignRight: true);
			y = MathF.Max(y, titleTop + (36f * scale));
		}

		return _kit.Grid(section.Items, y, section.Items.Length, MainView.Describe) + (24f * scale);
	}
}
