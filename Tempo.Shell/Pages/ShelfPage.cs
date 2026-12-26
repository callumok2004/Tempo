using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Theming;

namespace Tempo.Shell.Pages;

public sealed record ShelfRequest(string Title, Func<CancellationToken, Task<Entity[]>> Load, Func<Entity, string>? Describe = null)
{
	public static ShelfRequest Of(string title, Entity[] items, Func<Entity, string>? describe = null) => new(title, _ => Task.FromResult(items), describe);
}

public sealed class ShelfPage : ScrollPage
{
	private readonly PageKit _kit;

	private ShelfRequest? _request;
	private Entity[] _items = [];
	private string? _status;
	private CancellationTokenSource? _loading;

	public ShelfPage(Action<Entity> open) => _kit = new PageKit(this, open);

	public void Open(ShelfRequest request) {
		if (ReferenceEquals(request, _request) && _status is null) return;

		_request = request;
		_items = [];
		_status = "Loading...";
		_loading?.Cancel();
		CancellationTokenSource loading = _loading = new CancellationTokenSource();
		ScrollToTop();

		_ = Task.Run(async () => {
			try {
				Entity[] items = await request.Load(loading.Token);

				Host.Post(() => {
					if (loading.IsCancellationRequested) return;

					_items = items;
					_status = items.Length == 0 ? "Nothing here." : null;
					Refresh();
				});
			}
			catch (Exception exception) when (exception is not OperationCanceledException) {
				Host.Post(() => {
					if (loading.IsCancellationRequested) return;

					_status = $"Couldn't load: {exception.Message}";
					Refresh();
				});
			}
		});
	}

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		float scale = Scale;
		float y = top + (24f * scale);

		_kit.Begin();

		if (_request is { } request) {
			painter.Text(PageKit.TitleFont(painter, request.Title, _kit.Width, PageKit.PageTitle), request.Title, _kit.Left, y, 44f * scale, Theme.Foreground);
			y += 64f * scale;

			if (_status is not null) painter.Text(painter.GetUi(14f), _status, _kit.Left, y, 24f * scale, Theme.DescriptionForeground);
			else y = _kit.Grid(_items, y, _items.Length, request.Describe);
		}

		_kit.End();
		return y + (48f * scale);
	}
}
