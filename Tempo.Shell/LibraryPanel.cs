using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell;

public sealed class LibraryPanel : CardPanel
{
	private const float TopHeight = 64f;
	private const float ChipsHeight = 44f;
	private const float ToolsHeight = 40f;
	private const float RowHeight = 58f;
	private const float CoverSize = 48f;
	private const float Padding = 16f;

	private enum Hit : byte
	{
		None,
		Clear,
		Filter,
		Selected,
		Sort,
		Row,
	}

	private readonly List<(Hit Kind, int Index, float X, float Y, float W, float H)> _targets = [];
	private readonly GlyphButton _create = new("add", 18f) { Fill = Theme.HoverOverlay, FillForeground = Theme.Foreground };
	private readonly GlyphButton _expand = new("expand", 16f);

	private const int PageSize = 50;

	private LibraryPage? _page;
	private readonly List<LibraryItem> _items = [];
	private readonly List<LibraryOption> _selected = [];
	private bool _loading;
	private int _hoveredTarget = -1;
	private int _pressedTarget = -1;

	public Action<LibraryItem>? Opened { get; set; }
	private string? _sort;
	private string? _status = "Loading...";
	private CancellationTokenSource? _load;
	private float _scroll;
	private int _hovered = -1;
	private int _pressed = -1;
	private bool _requested;

	public LibraryPanel() : base(string.Empty) {
		AddChild(_create);
		AddChild(_expand);
	}

	private float ListTop => (TopHeight + ChipsHeight + ToolsHeight) * Scale;

	public void Reload() {
		CancellationTokenSource load = new();
		Interlocked.Exchange(ref _load, load)?.Cancel();
		string[] filters = [.. _selected.Select(option => option.Id)];
		string? sort = _sort;

		_loading = true;
		Repaint();

		_ = Task.Run(async () => {
			try {
				for (int offset = 0; ; offset += PageSize) {
					LibraryPage page = await Catalog.GetLibraryAsync(filters, sort, offset, PageSize, load.Token);
					bool done = page.Items.Length == 0 || offset + page.Items.Length >= page.Total;
					int start = offset;

					Host.Post(() => {
						if (load.IsCancellationRequested) return;

						if (start == 0) {
							_page = page;
							_sort = page.SortOrder;
							_items.Clear();
							_scroll = 0f;
							_hovered = -1;
						}

						_items.AddRange(page.Items);
						_status = _items.Count == 0 && done ? "Nothing here yet." : null;
						_loading = !done;
						Repaint();
					});

					if (done) return;
				}
			}
			catch (OperationCanceledException) when (load.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => {
					_loading = false;
					_status = $"Couldn't load your library: {exception.Message}";
					Repaint();
				});
			}
		});
	}

	public override void PerformLayout() {
		float scale = Scale;
		float button = 32f * scale;
		float top = ((TopHeight * scale) - button) / 2f;

		_expand.SetBounds(Wide - (Padding * scale) - button, top, button, button);
		_create.SetBounds(_expand.X - button - (8f * scale), top, button, button);
	}

	private int RowAt(float y) {
		if (y < ListTop) return -1;

		int index = (int)((y - ListTop + _scroll) / (RowHeight * Scale));
		return index >= 0 && index < _items.Count ? index : -1;
	}

	private int TargetAt(float x, float y) {
		for (int i = 0; i < _targets.Count; i++) {
			(_, _, float tx, float ty, float tw, float th) = _targets[i];

			if (x >= tx && x <= tx + tw && y >= ty && y <= ty + th) return i;
		}

		return -1;
	}

	public override void OnCursorMoved(float x, float y) {
		int row = RowAt(y);
		int target = TargetAt(x, y);

		Cursor = row >= 0 || target >= 0 ? CursorCode.Hand : CursorCode.Arrow;

		if (row == _hovered && target == _hoveredTarget) return;

		_hovered = row;
		_hoveredTarget = target;
		Repaint();
	}

	public override void OnCursorExited() {
		_hovered = -1;
		_hoveredTarget = -1;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return false;

		_pressedTarget = TargetAt(x, y);
		_pressed = _pressedTarget >= 0 ? -1 : RowAt(y);
		Repaint();
		return _pressedTarget >= 0 || _pressed >= 0;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		int target = TargetAt(x, y);
		int pressedTarget = _pressedTarget;
		int row = RowAt(y);
		int pressedRow = _pressed;

		_pressedTarget = -1;
		_pressed = -1;
		Repaint();

		if (button != MouseButton.Left) return true;

		if (pressedTarget >= 0 && target == pressedTarget) {
			Activate(_targets[target].Kind, _targets[target].Index);
			return true;
		}

		if (row >= 0 && row == pressedRow) Opened?.Invoke(_items[row]);

		return true;
	}

	private void Activate(Hit kind, int index) {
		switch (kind) {
			case Hit.Clear:
				_selected.Clear();
				break;
			case Hit.Selected when index < _selected.Count:
				_selected.RemoveRange(index, _selected.Count - index);
				break;
			case Hit.Filter when _page is not null && index < _page.Filters.Length:
				_selected.Add(_page.Filters[index]);
				break;
			case Hit.Sort when _page is { SortOrders.Length: > 0 } page:
				int current = Array.FindIndex(page.SortOrders, option => option.Id == _sort);
				_sort = page.SortOrders[(current + 1) % page.SortOrders.Length].Id;
				break;
			default:
				return;
		}

		Reload();
	}

	public override bool OnMouseWheeled(int delta, float x, float y) {
		float content = _items.Count * RowHeight * Scale;
		float visible = Tall - ListTop;
		float next = Math.Clamp(_scroll - (delta / 120f * RowHeight * 2f * Scale), 0f, MathF.Max(0f, content - visible));

		if (next == _scroll) return true;

		_scroll = next;
		_hovered = -1;
		Repaint();
		return true;
	}

	public override void Paint(IPainter painter) {
		if (!_requested) {
			_requested = true;
			Reload();
		}

		float scale = Scale;
		float left = ScreenX + (Padding * scale);

		_targets.Clear();

		Draw.Text(painter, painter.GetUi(16f, strong: true), "Your Library", left, ScreenY, TopHeight * scale, Theme.Foreground);

		PaintChips(painter, scale);
		PaintTools(painter, scale);

		if (_items.Count == 0) {
			Draw.Text(painter, painter.GetUi(13f), _status ?? (_loading ? "Loading..." : string.Empty), left, ScreenY + ListTop, 32f * scale, Theme.DescriptionForeground);
			return;
		}

		PaintRows(painter, scale);
	}

	private void PaintChips(IPainter painter, float scale) {
		float x = Padding * scale;
		float height = 32f * scale;
		float y = (TopHeight * scale) + ((ChipsHeight * scale) - height) / 2f;
		ITextFont font = painter.GetUi(13f);

		painter.PushClip(ScreenX, ScreenY + y, Wide - (Padding * scale), height);

		if (_selected.Count > 0) {
			Color background = ChipColor(Theme.ButtonSecondaryBackground);
			painter.FillCircle(ScreenX + x + (height / 2f), ScreenY + y + (height / 2f), height / 2f, background);
			Draw.Icon(painter, "dismiss", ScreenX + x + (height / 2f), ScreenY + y + (height / 2f), 14f * scale, Theme.Foreground);
			_targets.Add((Hit.Clear, 0, x, y, height, height));
			x += height + (8f * scale);
		}

		for (int i = 0; i < _selected.Count; i++) {
			LibraryOption option = _selected[i];
			float width = font.Measure(option.Name) + (24f * scale);
			int target = _targets.Count;
			Color background = target == _pressedTarget ? Theme.ButtonBackground.WithAlpha(0.7f) : target == _hoveredTarget ? Theme.ButtonHoverBackground : Theme.Accent;
			painter.FillRoundedRectangle(ScreenX + x, ScreenY + y, width, height, height / 2f, background);
			Draw.Text(painter, font, option.Name, ScreenX + x + (12f * scale), ScreenY + y, height, Theme.ButtonForeground);
			_targets.Add((Hit.Selected, i, x, y, width, height));
			x += width + (8f * scale);
		}

		if (_page is not null) {
			for (int i = 0; i < _page.Filters.Length; i++) {
				LibraryOption filter = _page.Filters[i];

				if (_selected.Exists(option => option.Id == filter.Id)) continue;

				float width = font.Measure(filter.Name) + (24f * scale);
				Color background = ChipColor(Theme.ButtonSecondaryBackground);
				painter.FillRoundedRectangle(ScreenX + x, ScreenY + y, width, height, height / 2f, background);
				Draw.Text(painter, font, filter.Name, ScreenX + x + (12f * scale), ScreenY + y, height, Theme.Foreground);
				_targets.Add((Hit.Filter, i, x, y, width, height));
				x += width + (8f * scale);
			}
		}

		painter.PopClip();
	}

	private Color ChipColor(Color normal) {
		int index = _targets.Count;

		if (index == _pressedTarget) return Theme.PressedOverlay.Over(Theme.ButtonSecondaryHoverBackground);

		return index == _hoveredTarget ? Theme.ButtonSecondaryHoverBackground : normal;
	}

	private void PaintTools(IPainter painter, float scale) {
		float y = (TopHeight + ChipsHeight) * scale;
		float height = ToolsHeight * scale;

		Draw.Icon(painter, "search", ScreenX + ((Padding + 10f) * scale), ScreenY + y + (height / 2f), 16f * scale, Theme.DescriptionForeground);

		if (_page is null) return;

		string sort = Array.Find(_page.SortOrders, option => option.Id == _sort)?.Name ?? "Recents";
		ITextFont font = painter.GetUi(13f);
		float iconX = ScreenX + Wide - ((Padding + 10f) * scale);
		float textX = iconX - (16f * scale) - font.Measure(sort);

		Draw.Text(painter, font, sort, textX, ScreenY + y, height, Theme.DescriptionForeground);
		Draw.Icon(painter, "queue", iconX, ScreenY + y + (height / 2f), 16f * scale, Theme.DescriptionForeground);
		_targets.Add((Hit.Sort, 0, textX - ScreenX - (8f * scale), y, ScreenX + Wide - textX, height));
	}

	private void PaintRows(IPainter painter, float scale) {
		float top = ScreenY + ListTop;
		float bottom = ScreenY + Tall - (8f * scale);
		float row = RowHeight * scale;
		float cover = CoverSize * scale;
		float left = ScreenX + (8f * scale);
		float right = ScreenX + Wide - (8f * scale);
		ITextFont title = painter.GetUi(15f);
		ITextFont subtitle = painter.GetUi(13f);
		string? playing = Player.GetTrack()?.Uri;

		painter.PushClip(ScreenX, top, Wide, bottom - top);

		for (int i = (int)(_scroll / row); i < _items.Count; i++) {
			float y = top + (i * row) - _scroll;

			if (y > bottom) break;

			LibraryItem item = _items[i];

			if (i == _hovered || i == _pressed) painter.FillRoundedRectangle(left, y, right - left, row, 6f * scale, i == _pressed ? Theme.ListActiveSelectionBackground : Theme.ListHoverBackground);

			float coverX = left + (8f * scale);
			float coverY = y + ((row - cover) / 2f);
			PaintCover(painter, item, coverX, coverY, cover, scale);

			float textX = coverX + cover + (12f * scale);
			painter.PushClip(textX, y, right - textX - (8f * scale), row);
			Draw.Text(painter, title, item.Name, textX, y + (8f * scale), 22f * scale, item.Uri == playing ? Theme.Accent : Theme.Foreground);

			float subtitleX = textX;

			if (item.Pinned) {
				Draw.Icon(painter, "pin", textX + (6f * scale), y + (40f * scale), 12f * scale, Theme.Accent);
				subtitleX += 16f * scale;
			}

			Draw.Text(painter, subtitle, item.Subtitle, subtitleX, y + (30f * scale), 20f * scale, Theme.DescriptionForeground);
			painter.PopClip();
		}

		painter.PopClip();
	}

	private void PaintCover(IPainter painter, LibraryItem item, float x, float y, float size, float scale) {
		switch (item.Kind) {
			case LibraryKind.Folder:
				painter.FillRoundedRectangle(x, y, size, size, 4f * scale, Theme.ButtonSecondaryBackground);
				Draw.Icon(painter, "folder", x + (size / 2f), y + (size / 2f), 24f * scale, Theme.DescriptionForeground);
				return;
			case LibraryKind.LocalFiles when item.ImageUrl is null:
				painter.FillRoundedRectangle(x, y, size, size, 4f * scale, Theme.Accent);
				Draw.Icon(painter, "folder", x + (size / 2f), y + (size / 2f), 24f * scale, Theme.ButtonForeground);
				return;
			case LibraryKind.Artist:
				Images.Draw(painter, item.ImageUrl, x, y, size, size, size / 2f, this);
				return;
			default:
				Images.Draw(painter, item.ImageUrl, x, y, size, size, 4f * scale, this);
				return;
		}
	}
}
