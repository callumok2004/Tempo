using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Common.Spotify;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Chrome;

public sealed class LibraryPanel : CardPanel
{
	private const float TopHeight = 64f;
	private const float ChipsHeight = 44f;
	private const float ToolsHeight = 40f;
	private const float Padding = 16f;
	private const int PageSize = 50;

	private readonly GlyphButton _create = new("add", 18f) { Fill = Theme.HoverOverlay, FillForeground = Theme.Foreground, Tip = "Create" };
	private readonly GlyphButton _expand = new("expand", 16f) { Tip = "Expand Your Library" };
	private readonly GlyphButton _clear;
	private readonly GlyphButton _sortIcon;
	private readonly LinkButton _sort;
	private readonly ControlPool<PillButton> _chips;
	private readonly LibraryList _list;

	private readonly List<LibraryOption> _selected = [];
	private LibraryPage? _page;
	private string? _sortId;
	private CancellationTokenSource? _load;
	private bool _requested;

	public LibraryPanel() : base(string.Empty) {
		_sortId = Layout.GetText("library.sort");

		foreach (string entry in Layout.GetList("library.filters")) {
			int tab = entry.IndexOf('\t');

			if (tab > 0) _selected.Add(new LibraryOption(entry[..tab], entry[(tab + 1)..]));
		}

		_clear = new GlyphButton("dismiss", 14f, () => {
			_selected.Clear();
			Apply();
		}) { Fill = Theme.ButtonSecondaryBackground, FillForeground = Theme.Foreground, Tip = "Clear filters" };
		_sort = new LinkButton(string.Empty, NextSort, 13f) { Font = FontRole.Ui, Underline = false };
		_sortIcon = new GlyphButton("queue", 16f, NextSort) { Tip = "Sort" };
		_chips = new ControlPool<PillButton>(this, static () => new PillButton { Font = FontRole.Ui });
		_list = new LibraryList(item => Opened?.Invoke(item));

		AddChild(_create);
		AddChild(_expand);
		AddChild(_clear);
		AddChild(_sort);
		AddChild(_sortIcon);
		AddChild(_list);
	}

	public Action<LibraryItem>? Opened { get; set; }

	private float ListTop => (TopHeight + ChipsHeight + ToolsHeight) * Scale;

	public void Reload() {
		CancellationTokenSource load = new();
		Interlocked.Exchange(ref _load, load)?.Cancel();
		string[] filters = [.. _selected.Select(option => option.Id)];
		string? sort = _sortId;

		_list.Loading = true;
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
							_sortId = page.SortOrder;
							_list.Reset();
							InvalidateLayout();
						}

						_list.Add(page.Items, done);
						Repaint();
					});

					if (done) return;
				}
			}
			catch (OperationCanceledException) when (load.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => _list.Fail($"Couldn't load your library: {exception.Message}"));
			}
		});
	}

	private void NextSort() {
		if (_page is not { SortOrders.Length: > 0 } page) return;

		int current = Array.FindIndex(page.SortOrders, option => option.Id == _sortId);
		_sortId = page.SortOrders[(current + 1) % page.SortOrders.Length].Id;
		Apply();
	}

	private void Apply() {
		InvalidateLayout();
		Layout.SetText("library.sort", _sortId);
		Layout.SetList("library.filters", _selected.Select(option => $"{option.Id}\t{option.Name}"));
		Reload();
	}

	public override void PerformLayout() {
		float scale = Scale;
		float button = 32f * scale;
		float top = ((TopHeight * scale) - button) / 2f;

		_expand.SetBounds(Wide - (Padding * scale) - button, top, button, button);
		_create.SetBounds(_expand.X - button - (8f * scale), top, button, button);
		_list.SetBounds(0f, ListTop, Wide, MathF.Max(0f, Tall - ListTop - (8f * scale)));
		PlaceChips(scale);
		PlaceTools(scale);
	}

	public override void Paint(IPainter painter) {
		if (!_requested) {
			_requested = true;
			Reload();
		}

		float scale = Scale;
		float toolsY = (TopHeight + ChipsHeight) * scale;
		Draw.Text(painter, painter.GetUi(16f, strong: true), "Your Library", ScreenX + (Padding * scale), ScreenY, TopHeight * scale, Theme.Foreground);
		Draw.Icon(painter, "search", ScreenX + ((Padding + 10f) * scale), ScreenY + toolsY + (ToolsHeight * scale / 2f), 16f * scale, Theme.DescriptionForeground);
	}

	private void PlaceChips(float scale) {
		float x = Padding * scale;
		float height = 32f * scale;
		float y = (TopHeight * scale) + (((ChipsHeight * scale) - height) / 2f);

		_chips.Begin();
		_clear.Visible = _selected.Count > 0;

		if (_clear.Visible) {
			_clear.SetBounds(x, y, height, height);
			x += height + (8f * scale);
		}

		for (int i = 0; i < _selected.Count; i++) {
			int index = i;
			x += Chip(_selected[i].Name, true, () => {
				_selected.RemoveRange(index, _selected.Count - index);
				Apply();
			}, x, y, height) + (8f * scale);
		}

		if (_page is not null) {
			foreach (LibraryOption filter in _page.Filters) {
				if (_selected.Exists(option => option.Id == filter.Id)) continue;

				LibraryOption chosen = filter;
				x += Chip(filter.Name, false, () => {
					_selected.Add(chosen);
					Apply();
				}, x, y, height) + (8f * scale);
			}
		}

		_chips.End();
	}

	private float Chip(string name, bool selected, Action action, float x, float y, float height) {
		float width = Ui is { } ui ? ui.GetFonts().GetUi(13f).Measure(name) + (32f * Scale) : 0f;

		if (x + width > Wide - (Padding * Scale)) return width;

		PillButton chip = _chips.Take();
		chip.SetText(name);
		chip.Primary = selected;
		chip.Action = action;
		return chip.Place(x, y, height);
	}

	private void PlaceTools(float scale) {
		float y = (TopHeight + ChipsHeight) * scale;
		float height = ToolsHeight * scale;

		_sort.Visible = _page is not null;
		_sortIcon.Visible = _page is not null;

		if (_page is null) return;

		float icon = 28f * scale;
		float iconX = Wide - ((Padding - 4f) * scale) - icon;
		_sortIcon.SetBounds(iconX, y + ((height - icon) / 2f), icon, icon);
		_sort.SetText(Array.Find(_page.SortOrders, option => option.Id == _sortId)?.Name ?? "Recents");
		float width = _sort.Measure();
		_sort.SetBounds(iconX - width - (4f * scale), y, width, height);
	}

	private sealed class LibraryList(Action<LibraryItem> open) : ScrollPage
	{
		private readonly List<LibraryItem> _items = [];
		private ControlPool<LibraryRow>? _pool;
		private string? _status = "Loading...";

		private ControlPool<LibraryRow> Rows => _pool ??= new ControlPool<LibraryRow>(this, () => new LibraryRow { Open = open });

		public bool Loading { get; set; }

		protected override bool DrawsCard => false;

		protected override float WheelStep => LibraryRow.Height * 2f;

		public void Reset() {
			_items.Clear();
			ScrollToTop();
		}

		public void Add(LibraryItem[] items, bool done) {
			_items.AddRange(items);
			Loading = !done;
			_status = _items.Count == 0 && done ? "Nothing here yet." : null;
			Refresh();
		}

		public void Fail(string message) {
			Loading = false;
			_status = message;
			Refresh();
		}

		protected override float Arrange(float top) {
		Canvas painter = Canvas;
			float scale = Scale;
			float row = LibraryRow.Height * scale;

			Rows.Begin();

			if (_items.Count == 0) {
				painter.Text(painter.GetUi(13f), _status ?? (Loading ? "Loading..." : string.Empty), (16f * scale), 0f, 32f * scale, Theme.DescriptionForeground);
				Rows.End();
				return 0f;
			}

			for (int i = Math.Max(0, (int)(-top / row)); i < _items.Count; i++) {
				float y = top + (i * row);

				if (y > Tall) break;

				LibraryRow item = Rows.Take();
				item.Item = _items[i];
				item.SetBounds(8f * scale, y, Wide - (16f * scale), row);
			}

			Rows.End();
			return top + (_items.Count * row);
		}
	}
}
