using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class LibraryRow : Panel
{
	public const float Height = 58f;
	private const float CoverSize = 48f;

	private bool _pressed;
	private bool _dragging;
	private float _pressY;
	private LibraryItem? _dragItem;

	public LibraryRow() => Cursor = CursorCode.Hand;

	public LibraryItem? Item { get; set; }

	public Action<LibraryItem>? Open { get; set; }

	public override void OnCursorEntered() => Repaint();

	public Func<LibraryItem, bool>? CanDrag { get; set; }

	public Action<LibraryItem, float>? DragMoved { get; set; }

	public Action<LibraryItem>? Dropped { get; set; }

	public override void OnCursorExited() {
		if (_dragging) return;

		_pressed = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (Item is not { } item) return false;

		if (button == MouseButton.Right) {
			ContextMenus.Collection(this, x, y, item.Uri, item.Kind == LibraryKind.Artist, item.Pinned);
			return true;
		}

		if (button != MouseButton.Left) return false;

		_pressed = true;
		_pressY = y;
		Ui?.SetMouseCapture(this);
		Repaint();
		return true;
	}

	public override void OnCursorMoved(float x, float y) {
		if (!_pressed || Item is not { } item) return;

		if (!_dragging) {
			if (MathF.Abs(y - _pressY) < 6f * Scale || CanDrag?.Invoke(item) != true) return;

			_dragging = true;
			_dragItem = item;
			Cursor = CursorCode.SizeNorthSouth;
		}

		DragMoved?.Invoke(_dragItem!, ScreenY + y);
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (!_pressed) return false;

		LibraryItem? dragged = _dragging ? _dragItem : null;
		_pressed = false;
		_dragging = false;
		_dragItem = null;
		Cursor = CursorCode.Hand;
		Ui?.SetMouseCapture(null);
		Repaint();

		if (dragged is not null) Dropped?.Invoke(dragged);
		else if (Item is not { } item) return true;
		else if (x >= 0f && y >= 0f && x < Wide && y < Tall) Open?.Invoke(item);

		return true;
	}

	public override void Paint(IPainter painter) {
		if (Item is not { } item) return;

		float scale = Scale;
		float cover = CoverSize * scale;

		if (_pressed || _dragging) painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, 6f * scale, Theme.ListActiveSelectionBackground);
		else if (IsCursorOver) painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, 6f * scale, Theme.ListHoverBackground);

		float coverX = ScreenX + (8f * scale);
		float coverY = ScreenY + ((Tall - cover) / 2f);
		PaintCover(painter, item, coverX, coverY, cover, scale);

		float textX = coverX + cover + (12f * scale);
		painter.PushClip(textX, ScreenY, MathF.Max(0f, ScreenX + Wide - textX - (8f * scale)), Tall);
		Draw.Text(painter, painter.GetUi(15f), item.Name, textX, ScreenY + (8f * scale), 22f * scale, Playback.IsCurrent(item.Uri) ? Theme.Accent : Theme.Foreground);

		float subtitleX = textX;

		if (item.Pinned) {
			Draw.Icon(painter, "pin", textX + (6f * scale), ScreenY + (40f * scale), 12f * scale, Theme.Accent);
			subtitleX += 16f * scale;
		}

		Draw.Text(painter, painter.GetUi(13f), item.Subtitle, subtitleX, ScreenY + (30f * scale), 20f * scale, Theme.DescriptionForeground);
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
