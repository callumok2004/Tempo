using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Chrome;

public sealed class NextSongCard : Panel
{
	public const float Height = 64f;
	public const float MaxWidth = 256f;
	private const float Padding = 8f;
	private const float Cover = 48f;
	private const float Gap = 4f;

	private bool _pressed;
	private string[]? _artistsFor;
	private string _artists = string.Empty;

	public NextSongCard() => Cursor = CursorCode.Hand;

	public TrackInfo? Next => Player.GetQueue() is [var next, ..] ? next.Track : null;

	public override void OnCursorEntered() => Repaint();

	public override void OnCursorExited() {
		_pressed = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (Next is not { } next) return false;

		if (button == MouseButton.Right) {
			ContextMenus.TrackInfo(this, x, y, next);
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

		if (x >= 0f && y >= 0f && x < Wide && y < Tall) Player.Next();

		return true;
	}

	public override void Paint(IPainter painter) {
		if (Next is not { } next) return;

		float scale = Scale;
		float radius = Lucid.Radius * scale;
		painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, radius, Theme.WindowBackground.WithAlpha(0.9f));
		painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, radius, _pressed ? Theme.PressedOverlay.Over(Theme.PlayerBackground) : IsCursorOver ? Theme.HoverOverlay.Over(Theme.PlayerBackground) : Theme.PlayerBackground);
		painter.StrokeRoundedRectangle(ScreenX + 0.5f, ScreenY + 0.5f, Wide - 1f, Tall - 1f, radius, Lucid.BorderThickness * scale, IsCursorOver ? Theme.CardBorderHover : Theme.CardBorder);

		float cover = Cover * scale;
		float x = ScreenX + (Padding * scale);
		float y = ScreenY + ((Tall - cover) / 2f);
		Images.Draw(painter, next.CoverUrl, x, y, cover, cover, Lucid.Radius * scale, this);

		float textX = x + cover + (Padding * scale);
		float textWidth = ScreenX + Wide - (Padding * scale) - textX;
		float line = 16f * scale;
		float top = ScreenY + ((Tall - (line * 2f) - (Gap * scale)) / 2f);

		if (_artistsFor != next.Artists) {
			_artistsFor = next.Artists;
			_artists = string.Join(", ", next.Artists);
		}

		painter.PushClip(textX, ScreenY, MathF.Max(0f, textWidth), Tall);
		Draw.Text(painter, painter.GetUi(13f), next.Name, textX, top, line, Theme.Foreground);
		Draw.Text(painter, painter.GetUi(11f), _artists, textX, top + line + (Gap * scale), line, Theme.DescriptionForeground);
		painter.PopClip();
	}
}
