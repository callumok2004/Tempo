using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class ArtistTile : Panel
{
	private bool _pressed;

	public ArtistTile() => Cursor = CursorCode.Hand;

	public Entity? Artist { get; set; }

	public Action<Entity>? Open { get; set; }

	public override void OnCursorEntered() => Repaint();

	public override void OnCursorExited() {
		_pressed = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (Artist is not { } artist) return false;

		if (button == MouseButton.Right) {
			ContextMenus.Entity(this, x, y, artist);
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

		if (x >= 0f && y >= 0f && x < Wide && y < Tall && Artist is { } artist) Open?.Invoke(artist);

		return true;
	}

	public override void Paint(IPainter painter) {
		if (Artist is not { } artist) return;

		float scale = Scale;

		if (IsCursorOver) painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, 12f * scale, _pressed ? Theme.PressedOverlay.Over(Theme.ListHoverBackground) : Theme.ListHoverBackground);

		float avatar = Tall - (16f * scale);
		Images.Draw(painter, artist.ImageUrl, ScreenX + (8f * scale), ScreenY + (8f * scale), avatar, avatar, avatar / 2f, this);
		Draw.Text(painter, painter.GetUi(13f), "Artist", ScreenX + avatar + (20f * scale), ScreenY + (22f * scale), 20f * scale, Theme.Foreground);
		Draw.Text(painter, painter.GetUi(15f, strong: true), artist.Name, ScreenX + avatar + (20f * scale), ScreenY + (42f * scale), 24f * scale, Theme.Foreground);
	}
}
