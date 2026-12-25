using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Chrome;

public sealed class SearchDropdown : Panel
{
	private const float HeaderHeight = 40f;
	private const float Padding = 8f;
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
	private float _scroll;
	private readonly Action<Entity> _remove;
	private readonly ControlPool<EntityItem> _rows;
	private readonly LinkButton _clear;

	public SearchDropdown(TextEntry entry, Action<string> openPage, Action<Entity> open) {
		_entry = entry;
		_openPage = openPage;
		_open = open;
		_debounce = new Timer(_ => Host.Post(RunSearch));

		entry.TextChanged = TextChanged;
		entry.KeyPreview = KeyPreview;
		entry.Submitted = Submit;
		entry.FocusLost = () => Host.Post(() => {
			if (Ui?.GetMouseOver() is not { } over || (!over.HasParent(this) && over != this)) Close();
		});

		_rows = new ControlPool<EntityItem>(this, () => new EntityItem {
			Activate = (entity, image) => Activate(entity, image),

			LinkFollowed = () => {
				Close();
				Ui?.SetFocus(null);
			},
		});
		_remove = entity => {
			SearchHistory.Remove(entity);
			Reposition();
			InvalidateLayout();
			Repaint();
		};
		_clear = new LinkButton("Clear recent searches", () => {
			SearchHistory.Clear();
			Reposition();
			InvalidateLayout();
			Repaint();
		}, 12f) { Font = FontRole.Ui };
		AddChild(_clear);
		ClipChildren = true;
	}

	public override bool DismissOnOutsideClick => false;

	public override bool DismissOnFocusLost => false;

	private bool ShowingHistory => _query.Length == 0;

	private IReadOnlyList<Entity> Items => ShowingHistory ? SearchHistory.Entries : _suggestions;

	public void Open() {
		if (IsPopup) return;

		_query = _entry.GetString().Trim();
		_selected = -1;
		_scroll = 0f;
		Reposition();
		InvalidateLayout();
		MakePopup();
	}

	public void Close() {
		_selected = -1;
		ClosePopup();
	}

	private void TextChanged() {
		_query = _entry.GetString().Trim();
		_selected = -1;
		_scroll = 0f;

		if (_query.Length == 0) {
			Interlocked.Exchange(ref _search, null)?.Cancel();
			_suggestions = [];
			_status = null;
		}
		else _debounce.Change(DebounceMs, Timeout.Infinite);

		if (!IsPopup) Open();

		Reposition();
		InvalidateLayout();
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
					InvalidateLayout();
					Repaint();
				});
			}
			catch (OperationCanceledException) when (search.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => {
					if (search.IsCancellationRequested) return;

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
			case KeyEnter when _selected >= 0 && _selected < Items.Count:
				Activate(Items[_selected], false);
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
		float top = 0f;

		for (int i = 0; i < _selected; i++) top += EntityItem.HeightOf(Items[i]);

		float view = Tall - ((HeaderHeight + (Padding * 2f)) * Scale);
		float height = EntityItem.HeightOf(Items[_selected]);

		if (top < _scroll) _scroll = top;
		else if (top + height > _scroll + view) _scroll = top + height - view;
		InvalidateLayout();
		Repaint();
	}

	private void Submit() {
		if (_query.Length == 0) return;

		Close();
		Ui?.SetFocus(null);
		_openPage(_query);
	}

	private void Activate(Entity entity, bool image) {
		if (entity.Kind == EntityKind.Query) {
			_entry.SetText(entity.Name);
			_query = entity.Name;
			Submit();
			return;
		}

		SearchHistory.Used(ShowingHistory ? null : _query, entity);

		if (image && entity.Kind is not (EntityKind.Genre or EntityKind.Profile)) {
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

		foreach (Entity entity in Items) body += EntityItem.HeightOf(entity);

		if (_status is not null || Items.Count == 0) body = MathF.Max(body, 48f * scale);

		float viewport = Ui?.GetViewportHeight() ?? 800f;
		float height = MathF.Min((HeaderHeight * scale) + body + (Padding * 2f * scale), viewport - y - _entry.Tall - (24f * scale));
		SetBounds(x, y + _entry.Tall + (Padding * scale), _entry.Wide, height);
	}

	public override void PerformLayout() {
		float scale = Scale;
		float left = 16f * scale;
		float top = Padding * scale;
		IReadOnlyList<Entity> items = Items;

		_clear.Visible = ShowingHistory && items.Count > 0;

		if (_clear.Visible) {
			float width = _clear.Measure();
			_clear.SetBounds(Wide - width - left, top, width, HeaderHeight * scale);
		}

		float listTop = top + (HeaderHeight * scale);
		float body = 0f;

		foreach (Entity entity in items) body += EntityItem.HeightOf(entity);

		_scroll = Math.Clamp(_scroll, 0f, MathF.Max(0f, body - (Tall - listTop - (Padding * scale))));
		float y = listTop - _scroll;
		_rows.Begin();

		for (int i = 0; i < items.Count; i++) {
			float height = EntityItem.HeightOf(items[i]);

			if (y + height > listTop && y < Tall) {
				EntityItem row = _rows.Take();
				row.Entity = items[i];
				row.Selected = i == _selected;
				row.Remove = ShowingHistory ? _remove : null;
				row.SetBounds(Padding * scale, y, Wide - (Padding * 2f * scale), height);
			}

			y += height;
		}

		_rows.End();
	}

	public override bool OnMouseWheeled(int delta, float x, float y) {
		_scroll -= delta / 120f * 80f * Scale;
		InvalidateLayout();
		Repaint();
		return true;
	}

	public override void Paint(IPainter painter) {
		float scale = Scale;
		float radius = Lucid.MediumRadius * scale;

		painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, radius, Theme.MenuBackground);
		painter.StrokeRoundedRectangle(ScreenX + 0.5f, ScreenY + 0.5f, Wide - 1f, Tall - 1f, radius, scale, Theme.CardBorder);

		float left = 16f * scale;
		float top = Padding * scale;

		Draw.Text(painter, painter.GetUi(14f, strong: true), ShowingHistory ? "Recent searches" : "Search results", ScreenX + left, ScreenY + top, HeaderHeight * scale, Theme.Foreground);

		if (Items.Count > 0) return;

		string message = _status ?? (ShowingHistory ? "Your recent searches will show here." : string.Empty);
		Draw.Text(painter, painter.GetUi(13f), message, ScreenX + left, ScreenY + top + (HeaderHeight * scale), 48f * scale, Theme.DescriptionForeground);
	}
}
