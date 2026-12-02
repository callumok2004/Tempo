using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell;

public sealed class SearchDropdown : Panel
{
	private const float RowHeight = 56f;
	private const float QueryRowHeight = 44f;
	private const float HeaderHeight = 40f;
	private const float Padding = 8f;
	private const float ImageSize = 40f;
	private const int MaxItems = 10;
	private const int DebounceMs = 150;
	private const uint KeyUp = 0x26;
	private const uint KeyDown = 0x28;
	private const uint KeyEnter = 0x0D;
	private const uint KeyEscape = 0x1B;

	private readonly TextEntry _entry;
	private readonly Action<string> _openPage;
	private readonly Action<Entity> _open;
	private readonly Timer _debounce;

	private Entity[] _suggestions = [];
	private CancellationTokenSource? _search;
	private string _query = string.Empty;
	private string? _status;
	private int _selected = -1;
	private int _hovered = -1;
	private bool _hoverImage;

	public SearchDropdown(TextEntry entry, Action<string> openPage, Action<Entity> open) {
		_entry = entry;
		_openPage = openPage;
		_open = open;
		_debounce = new Timer(_ => Host.Post(RunSearch));

		entry.TextChanged = TextChanged;
		entry.KeyPreview = KeyPreview;
		entry.Submitted = Submit;
		entry.FocusLost = () => Host.Post(() => {
			if (!IsCursorOver) Close();
		});
	}

	public override bool DismissOnOutsideClick => false;

	public override bool DismissOnFocusLost => false;

	private bool ShowingHistory => _query.Length == 0;

	private IReadOnlyList<Entity> Items => ShowingHistory ? SearchHistory.Entries : _suggestions;

	private float HeightOf(Entity entity) => (entity.Kind == EntityKind.Query ? QueryRowHeight : RowHeight) * Scale;

	public void Open() {
		if (IsPopup) return;

		_query = _entry.GetString().Trim();
		_selected = -1;
		Reposition();
		MakePopup();
	}

	public void Close() {
		_selected = -1;
		ClosePopup();
	}

	private void TextChanged() {
		_query = _entry.GetString().Trim();
		_selected = -1;

		if (_query.Length == 0) {
			Interlocked.Exchange(ref _search, null)?.Cancel();
			_suggestions = [];
			_status = null;
		}
		else _debounce.Change(DebounceMs, Timeout.Infinite);

		if (!IsPopup) Open();

		Reposition();
		Repaint();
	}

	private void RunSearch() {
		string query = _query;

		if (query.Length == 0) return;

		CancellationTokenSource search = new();
		Interlocked.Exchange(ref _search, search)?.Cancel();

		if (_suggestions.Length == 0) _status = "Searching...";

		Repaint();

		_ = Task.Run(async () => {
			try {
				Entity[] results = await Catalog.SuggestAsync(query, search.Token);

				Host.Post(() => {
					if (search.IsCancellationRequested || query != _query) return;

					_suggestions = results.Length > MaxItems ? results[..MaxItems] : results;
					_status = results.Length == 0 ? $"No results for \"{query}\"" : null;
					Reposition();
					Repaint();
				});
			}
			catch (OperationCanceledException) when (search.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => {
					_status = $"Search failed: {exception.Message}";
					Repaint();
				});
			}
		});
	}

	private bool KeyPreview(uint key, KeyModifiers modifiers) {
		switch (key) {
			case KeyDown:
				if (!IsPopup) Open();

				Select(_selected + 1);
				return true;
			case KeyUp:
				Select(_selected - 1);
				return true;
			case KeyEnter when _selected >= 0:
				Activate(_selected, false);
				return true;
			case KeyEscape:
				Close();
				Ui?.SetFocus(null);
				return true;
		}

		return false;
	}

	private void Select(int index) {
		int count = Items.Count;

		if (count == 0) return;

		_selected = index < 0 ? count - 1 : index >= count ? 0 : index;
		Repaint();
	}

	private void Submit() {
		if (_query.Length == 0) return;

		Close();
		Ui?.SetFocus(null);
		_openPage(_query);
	}

	private void Activate(int index, bool image) {
		IReadOnlyList<Entity> items = Items;

		if (index < 0 || index >= items.Count) return;

		Entity entity = items[index];

		if (entity.Kind == EntityKind.Query) {
			_entry.SetText(entity.Name);
			_query = entity.Name;
			Submit();
			return;
		}

		SearchHistory.Used(ShowingHistory ? null : _query, entity);

		if (image) {
			Playback.Toggle(entity);
			Repaint();
			return;
		}

		Close();
		Ui?.SetFocus(null);
		_open(entity);
	}

	private void Reposition() {
		if (_entry.Parent is null) return;

		(float x, float y) = _entry.GetAbsPos();
		float scale = Scale;
		float body = 0f;

		foreach (Entity entity in Items) body += HeightOf(entity);

		if (_status is not null || Items.Count == 0) body = MathF.Max(body, 48f * scale);

		float viewport = Ui?.GetViewportHeight() ?? 800f;
		float height = MathF.Min((HeaderHeight * scale) + body + (Padding * 2f * scale), viewport - y - _entry.Tall - (24f * scale));
		SetBounds(x, y + _entry.Tall + (Padding * scale), _entry.Wide, height);
	}

	private (int Index, bool Image) HitAt(float x, float y) {
		float scale = Scale;
		float top = (Padding + HeaderHeight) * scale;

		if (y < top) return (-1, false);

		IReadOnlyList<Entity> items = Items;

		for (int i = 0; i < items.Count; i++) {
			float height = HeightOf(items[i]);

			if (y < top + height) {
				float imageLeft = 16f * scale;
				bool image = items[i].Kind != EntityKind.Query && x >= imageLeft && x <= imageLeft + (ImageSize * scale);
				return (i, image);
			}

			top += height;
		}

		return (-1, false);
	}

	public override void OnCursorMoved(float x, float y) {
		(int row, bool image) = HitAt(x, y);

		if (row == _hovered && image == _hoverImage) return;

		_hovered = row;
		_hoverImage = image;
		Cursor = row >= 0 ? CursorCode.Hand : CursorCode.Arrow;
		Repaint();
	}

	public override void OnCursorExited() {
		_hovered = -1;
		_hoverImage = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) => true;

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return true;

		if (ShowingHistory && y < (Padding + HeaderHeight) * Scale && x > Wide - (160f * Scale)) {
			SearchHistory.Clear();
			Reposition();
			Repaint();
			return true;
		}

		(int row, bool image) = HitAt(x, y);

		if (row >= 0) Activate(row, image);

		return true;
	}

	public override void Paint(IPainter painter) {
		float scale = Scale;
		float radius = Lucid.Radius * scale;

		painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, radius, Theme.MenuBackground);
		painter.StrokeRoundedRectangle(ScreenX + 0.5f, ScreenY + 0.5f, Wide - 1f, Tall - 1f, radius, scale, Theme.CardBorder);
		painter.PushRoundedClip(ScreenX, ScreenY, Wide, Tall, radius);

		float left = ScreenX + (16f * scale);
		float top = ScreenY + (Padding * scale);
		IReadOnlyList<Entity> items = Items;

		Draw.Text(painter, painter.GetUi(14f, strong: true), ShowingHistory ? "Recent searches" : "Search results", left, top, HeaderHeight * scale, Theme.Foreground);

		if (ShowingHistory && items.Count > 0) {
			ITextFont clear = painter.GetUi(12f);
			Draw.Text(painter, clear, "Clear recent searches", ScreenX + Wide - clear.Measure("Clear recent searches") - (16f * scale), top, HeaderHeight * scale, Theme.DescriptionForeground);
		}

		float y = top + (HeaderHeight * scale);

		if (items.Count == 0) {
			string message = _status ?? (ShowingHistory ? "Your recent searches will show here." : string.Empty);
			Draw.Text(painter, painter.GetUi(13f), message, left, y, 48f * scale, Theme.DescriptionForeground);
			painter.PopRoundedClip();
			return;
		}

		for (int i = 0; i < items.Count; i++) {
			Entity entity = items[i];
			float height = HeightOf(entity);

			if (i == _selected || i == _hovered) painter.FillRoundedRectangle(ScreenX + (Padding * scale), y, Wide - (Padding * 2f * scale), height, 4f * scale, i == _selected ? Theme.ListActiveSelectionBackground : Theme.ListHoverBackground);

			EntityRow.Paint(painter, this, entity, left, y, Wide - (32f * scale), height, ImageSize * scale, i == _hovered && _hoverImage, i == _hovered);
			y += height;
		}

		painter.PopRoundedClip();
	}
}
