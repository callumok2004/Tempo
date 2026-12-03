using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class Tooltip : Panel
{
	private const int DelayMs = 500;

	private static readonly Tooltip Shared = new();
	private static readonly Timer Delay = new(_ => Host.Post(Shared.Reveal));

	private Panel? _anchor;
	private string _text = string.Empty;

	public override bool DismissOnOutsideClick => true;

	public override bool DismissOnFocusLost => false;

	public static void Hover(Panel anchor, string? text) {
		if (string.IsNullOrEmpty(text)) return;

		Shared._anchor = anchor;
		Shared._text = text;
		Delay.Change(DelayMs, Timeout.Infinite);
	}

	public static void Leave(Panel anchor) {
		if (Shared._anchor != anchor) return;

		Shared._anchor = null;
		Delay.Change(Timeout.Infinite, Timeout.Infinite);

		if (Shared.IsPopup) Shared.ClosePopup();
	}

	private void Reveal() {
		if (_anchor is not { IsCursorOver: true } anchor || Ui?.GetFonts() is not { } fonts) return;

		float scale = Scale;
		ITextFont font = fonts.GetUi(13f, strong: true);
		float width = font.Measure(_text) + (16f * scale);
		float height = 28f * scale;
		(float x, float y) = anchor.GetAbsPos();
		float left = MathF.Max(8f * scale, x + ((anchor.Wide - width) / 2f));
		float top = y - height - (8f * scale);

		if (top < 0f) top = y + anchor.Tall + (8f * scale);

		SetBounds(left, top, width, height);

		if (!IsPopup) MakePopup();

		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) => false;

	public override void Paint(IPainter painter) {
		float scale = Scale;
		painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, 4f * scale, Theme.MenuBackground);
		Draw.Text(painter, painter.GetUi(13f, strong: true), _text, ScreenX + (8f * scale), ScreenY, Tall, Theme.Foreground);
	}
}
