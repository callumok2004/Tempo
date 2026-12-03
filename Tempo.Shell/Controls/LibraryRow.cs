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

	public LibraryRow() => Cursor = CursorCode.Hand;

	public LibraryItem? Item { get; set; }

	public Action<LibraryItem>? Open { get; set; }

	public override void OnCursorEntered() => Repaint();

	public override void OnCursorExited() {
		_pressed = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (Item is not { } item) return false;

		if (button == MouseButton.Right) {
			ContextMenus.Collection(this, x, y, item.Uri, item.Kind == LibraryKind.Artist);
			return true;
		}

		if (button != MouseButton.Left) return false;

		_pressed = true;
		Repaint();
		return true;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (!_pressed) return false;

		_pressed = false;
		Repaint();

		if (x >= 0f && y >= 0f && x < Wide && y < Tall && Item is { } item) Open?.Invoke(item);

		return true;
	}

	public override void Paint(IPainter painter) {
		if (Item is not { } item) return;

		float scale = Scale;
		float cover = CoverSize * scale;

		if (_pressed) painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, 6f * scale, Theme.ListActiveSelectionBackground);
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
