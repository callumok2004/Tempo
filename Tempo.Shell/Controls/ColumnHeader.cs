using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class ColumnHeader : Panel
{
	private bool _pressed;

	public ColumnHeader(string text, string? icon, Action clicked) {
		Text = text;
		Icon = icon;
		Clicked = clicked;
		Cursor = CursorCode.Hand;
	}

	public string Text { get; set; }

	public string? Icon { get; set; }

	public Action Clicked { get; set; }

	public bool Active { get; set; }

	public bool Descending { get; set; }

	public bool AlignRight { get; set; }

	public override void OnCursorEntered() => Repaint();

	public override void OnCursorExited() {
		_pressed = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return false;

		_pressed = true;
		return true;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (!_pressed) return false;

		_pressed = false;

		if (x >= 0f && y >= 0f && x < Wide && y < Tall) Clicked();

		return true;
	}

	public override void Paint(IPainter painter) {
		float scale = Scale;
		Color color = Active ? Theme.Accent : IsCursorOver ? Theme.Foreground : Theme.DescriptionForeground;

		if (Icon is { } icon) {
			float size = 16f * scale;
			float centre = AlignRight ? ScreenX + Wide - (size / 2f) - (16f * scale) : ScreenX + (size / 2f);
			Draw.Icon(painter, icon, centre, ScreenY + (Tall / 2f), size, color);

			if (Active) Draw.Chevron(painter, centre + (18f * scale), ScreenY + (Tall / 2f), scale, !Descending);

			return;
		}

		ITextFont font = painter.GetUi(13f);
		Draw.Text(painter, font, Text, ScreenX, ScreenY, Tall, color);

		if (Active) Draw.Chevron(painter, ScreenX + font.Measure(Text) + (10f * scale), ScreenY + (Tall / 2f), scale, !Descending);
	}
}
