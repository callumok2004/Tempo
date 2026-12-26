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
	private bool _stale;
	private bool _failed;
	private readonly ChipStrip _strip;

	private sealed class ChipStrip : Panel
	{
		private readonly LibraryPanel _owner;

		public ChipStrip(LibraryPanel owner) {
			_owner = owner;
			ClipChildren = true;
		}

		public float Offset { get; set; }

		public float Content { get; set; }

		public override bool OnMouseWheeled(int delta, float x, float y) => ScrollBy(-delta);

		public override bool OnMouseHorizontalWheeled(int delta, float x, float y) => ScrollBy(delta);

		private bool ScrollBy(int delta) {
			float next = Math.Clamp(Offset + (delta / 120f * 60f * Scale), 0f, MathF.Max(0f, Content - Wide));

			if (next == Offset) return false;

			Offset = next;
			_owner.InvalidateLayout();
			return true;
		}
	}

	public LibraryPanel() : base(string.Empty) {
		_sortId = Layout.GetText("library.sort");

		foreach (string entry in Layout.GetList("library.filters")) {
			int tab = entry.IndexOf('\t');

			if (tab > 0) _selected.Add(new LibraryOption(entry[..tab], entry[(tab + 1)..]));
		}

		_clear = new GlyphButton("dismiss", 14f, () => {
			_selected.Clear();
			ApplyFilters();
		}) { Fill = Theme.ButtonSecondaryBackground, FillForeground = Theme.Foreground, Tip = "Clear filters" };
		_sort = new LinkButton(string.Empty, NextSort, 13f) { Font = FontRole.Ui, Underline = false };
		_sortIcon = new GlyphButton("queue", 16f, NextSort) { Tip = "Sort" };
		_strip = new ChipStrip(this);
		_chips = new ControlPool<PillButton>(_strip, static () => new PillButton { Font = FontRole.Ui });
		_list = new LibraryList(item => Opened?.Invoke(item), () => _sortId?.StartsWith("Custom", StringComparison.Ordinal) == true && _selected.TrueForAll(static option => option.Id == "Playlists"), Reload);

		AddChild(_create);
		AddChild(_expand);
		AddChild(_strip);
		_strip.AddChild(_clear);
		AddChild(_sort);
		AddChild(_sortIcon);
		AddChild(_list);
		BindChips();
		Connect.OnLibraryChanged(() => Host.Post(() => Load(true)));
		ContextMenus.LibraryChanged = () => Load(true);
	}

	public Action<LibraryItem>? Opened { get; set; }

	private float ListTop => (TopHeight + ChipsHeight + ToolsHeight) * Scale;

	public void Reload() => Load(false);

	public void SessionChanged() {
		if (_failed && Session.GetState() == SessionState.Connected) Reload();
	}

	private void Load(bool keepScroll) {
		CancellationTokenSource load = new();
		Interlocked.Exchange(ref _load, load)?.Cancel();
		_failed = false;
		string[] filters = [.. _selected.Select(option => option.Id)];
		string? sort = _sortId;

		if (!keepScroll) {
			_list.Loading = true;
			Repaint();
		}

		_ = Task.Run(async () => {
			try {
				List<LibraryItem>? gathered = keepScroll ? [] : null;

				for (int offset = 0; ; offset += PageSize) {
					LibraryPage page = await Catalog.GetLibraryAsync(filters, sort, offset, PageSize, load.Token);
					bool done = page.Items.Length == 0 || offset + page.Items.Length >= page.Total;
					int start = offset;

					if (gathered is not null) {
						gathered.AddRange(page.Items);

						if (!done) continue;

						LibraryItem[] all = [.. gathered];

						Host.Post(() => {
							if (load.IsCancellationRequested || _list.Dragging) return;

							_page = page with { Items = all };
							_sortId = page.SortOrder;
							_stale = false;
							BindChips();
							_list.Reset(true);
							_list.Add(all, true);
							InvalidateLayout();
						});

						return;
					}

					Host.Post(() => {
						if (load.IsCancellationRequested) return;

						if (start == 0) {
							_page = page;
							_sortId = page.SortOrder;
							_stale = false;
							BindChips();
							_list.Reset(keepScroll);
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
				Tempo.Core.Log.Write($"Library failed: {exception.Message}");

				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_failed = true;
					_list.Fail($"Couldn't load your library: {exception.Message}");
				});
			}
		});
	}

	private void NextSort() {
		if (_page is not { SortOrders.Length: > 0 } page) return;

		int current = Array.FindIndex(page.SortOrders, option => option.Id == _sortId);
		_sortId = page.SortOrders[(current + 1) % page.SortOrders.Length].Id;
		Apply();
	}

	private void ApplyFilters() {
		_stale = true;
		BindChips();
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

		Draw.Text(painter, painter.GetUi(16f, strong: true), "Your Library", ScreenX + (Padding * Scale), ScreenY, TopHeight * Scale, Theme.Foreground);
	}

	private void BindChips() {
		_chips.Begin();
		_clear.Visible = _selected.Count > 0;

		for (int i = 0; i < _selected.Count; i++) BindSelected(i);

		if (_page is not null && !_stale) {
			foreach (LibraryOption filter in _page.Filters)
				if (!IsSelected(filter)) BindFilter(filter);
		}

		_chips.End();
	}

	private bool IsSelected(LibraryOption filter) {
		foreach (LibraryOption option in _selected)
			if (option.Id == filter.Id) return true;

		return false;
	}

	private void BindSelected(int index) => Bind(_selected[index].Name, true, () => {
		_selected.RemoveRange(index, _selected.Count - index);
		ApplyFilters();
	});

	private void BindFilter(LibraryOption filter) => Bind(filter.Name, false, () => {
		_selected.Add(filter);
		ApplyFilters();
	});

	private void Bind(string name, bool selected, Action action) {
		PillButton chip = _chips.Take();
		chip.SetText(name);
		chip.Primary = selected;
		chip.Action = action;
	}

	private void PlaceChips(float scale) {
		float height = 32f * scale;
		float stripWidth = MathF.Max(0f, Wide - (Padding * 2f * scale));
		_strip.SetBounds(Padding * scale, (TopHeight * scale) + (((ChipsHeight * scale) - height) / 2f), stripWidth, height);

		float x = -_strip.Offset;
		float y = 0f;

		if (_clear.Visible) {
			_clear.SetBounds(x, y, height, height);
			x += height + (8f * scale);
		}

		for (int i = 0; i < _chips.Count; i++) x += _chips[i].Place(x, y, height) + (8f * scale);

		_strip.Content = x + _strip.Offset - (8f * scale);

		float limit = MathF.Max(0f, _strip.Content - stripWidth);

		if (_strip.Offset <= limit) return;

		_strip.Offset = limit;
		PlaceChips(scale);
	}

	private string SortName(LibraryPage page) {
		foreach (LibraryOption option in page.SortOrders)
			if (option.Id == _sortId) return option.Name;

		return "Recents";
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
		_sort.SetText(SortName(_page));
		float width = _sort.Measure();
		_sort.SetBounds(iconX - width - (4f * scale), y, width, height);
	}

	private sealed class LibraryList(Action<LibraryItem> open, Func<bool> canReorder, Action reload) : ScrollPage
	{
		private readonly List<LibraryItem> _items = [];
		private ControlPool<LibraryRow>? _pool;
		private string? _status = "Loading...";
		private int _dropIndex = -1;
		private bool _dropAfter;

		private ControlPool<LibraryRow> Rows => _pool ??= new ControlPool<LibraryRow>(this, () => new LibraryRow { Open = open, CanDrag = CanDrag, DragMoved = DragMoved, Dropped = Drop });

		private bool CanDrag(LibraryItem item) => item.Kind == LibraryKind.Playlist && item.Uri.StartsWith("spotify:playlist:", StringComparison.Ordinal) && !Loading && canReorder();

		private bool IsValidTarget(LibraryItem dragged, int index) {
			if ((uint)index >= (uint)_items.Count) return false;

			LibraryItem target = _items[index];
			return target.Kind == LibraryKind.Playlist && target.Uri.StartsWith("spotify:playlist:", StringComparison.Ordinal) && target.Uri != dragged.Uri && target.Pinned == dragged.Pinned;
		}

		public bool Dragging { get; private set; }

		private void DragMoved(LibraryItem dragged, float screenY) {
			Dragging = true;
			float row = LibraryRow.Height * Scale;
			float local = screenY - ScreenY;
			float edge = row / 2f;

			if (local < edge) Scroll = MathF.Max(0f, Scroll - (row / 4f));
			else if (local > Tall - edge) Scroll += row / 4f;

			float position = (local + Scroll) / row;
			int index = (int)MathF.Floor(position);
			bool after = position - index >= 0.5f;

			if (!IsValidTarget(dragged, index)) index = -1;

			if (index == _dropIndex && after == _dropAfter) return;

			_dropIndex = index;
			_dropAfter = after;
			Repaint();
		}

		private void Drop(LibraryItem dragged) {
			int index = _dropIndex;
			bool after = _dropAfter;
			_dropIndex = -1;
			Dragging = false;
			Repaint();

			if (!IsValidTarget(dragged, index) || !canReorder()) return;

			int from = _items.FindIndex(item => item.Uri == dragged.Uri);

			if (from < 0 || (after && from == index + 1) || (!after && from == index - 1)) return;

			LibraryItem target = _items[index];
			_items.RemoveAt(from);
			int to = _items.IndexOf(target) + (after ? 1 : 0);
			_items.Insert(to, dragged);
			Refresh();

			_ = Task.Run(async () => {
				try {
					await Content.MovePlaylistAsync(dragged.Uri, target.Uri, after, CancellationToken.None);
				}
				catch (Exception exception) {
					Tempo.Core.Log.Write($"Library move failed: {exception.Message}");
					Host.Post(reload);
				}
			});
		}

		public override void PostChildPaint(IPainter painter) {
			base.PostChildPaint(painter);

			if (_dropIndex < 0) return;

			float scale = Scale;
			float row = LibraryRow.Height * scale;
			float y = ScreenY - Scroll + ((_dropIndex + (_dropAfter ? 1 : 0)) * row);
			painter.PushClip(ScreenX, ScreenY, Wide, Tall);
			painter.FillRoundedRectangle(ScreenX + (8f * scale), y - scale, Wide - (16f * scale), 2f * scale, scale, Theme.Accent);
			painter.PopClip();
		}

		public bool Loading { get; set; }

		protected override bool DrawsCard => false;

		protected override float WheelStep => LibraryRow.Height * 2f;

		public void Reset(bool keepScroll) {
			_items.Clear();

			if (!keepScroll) ScrollToTop();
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
			return top + (_items.Count * row) + ((NextSongCard.Height + 16f) * scale);
		}
	}
}
