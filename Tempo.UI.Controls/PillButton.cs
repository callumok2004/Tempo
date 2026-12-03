using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.UI.Controls;

public sealed class PillButton : Button
{
	public PillButton() {
		Alignment = TextAlignment.Center;
		Font = FontRole.UiStrong;
		FontSize = 13f;
		Padding = new Thickness(16f, 0f, 16f, 0f);
	}

	public PillButton(ReadOnlySpan<char> text, Action action, bool primary = false) : this() {
		SetText(text);
		Action = action;
		Primary = primary;
	}

	public bool Primary {
		get;
		set {
			if (field == value) return;

			field = value;
			Repaint();
		}
	}

	public float Measure() => Ui is { } ui ? MeasureContents(FontFor(ui.GetFonts()), Scale) + ((Padding.Left + Padding.Right) * Scale) : Wide;

	public float Place(float x, float y, float height) {
		float width = Measure();
		SetBounds(x, y, width, height);
		return width;
	}

	public bool Outline {
		get;
		set {
			if (field == value) return;

			field = value;
			Repaint();
		}
	}

	public override void PaintBackground(IPainter painter) {
		if (Outline) {
			float stroke = Scale;
			float grow = Enabled && IsPressed ? 0.97f : Enabled && IsCursorOver ? 1.02f : 1f;
			float width = Wide * grow;
			float tall = Tall * grow;
			float left = ScreenX + ((Wide - width) / 2f) + (stroke / 2f);
			float top = ScreenY + ((Tall - tall) / 2f) + (stroke / 2f);
			Color border = !Enabled ? Theme.DescriptionForeground.WithAlpha(0.5f) : IsCursorOver ? Theme.Foreground : Theme.DescriptionForeground;
			painter.StrokeRoundedRectangle(left, top, width - stroke, tall - stroke, (tall - stroke) / 2f, stroke, border);
			return;
		}

		Color fill = Primary ? Theme.ButtonBackground : Theme.ButtonSecondaryBackground;

		if (!Enabled) fill = fill.WithAlpha(fill.A * 0.5f);
		else if (IsPressed) fill = Theme.PressedOverlay.Over(fill);
		else if (IsCursorOver || Active) fill = Theme.HoverOverlay.Over(fill);

		float inset = Enabled && IsPressed ? 1.5f * Scale : 0f;
		float height = Tall - (inset * 2f);
		painter.FillRoundedRectangle(ScreenX + inset, ScreenY + inset, Wide - (inset * 2f), height, height / 2f, fill);
	}

	public override void Paint(IPainter painter) {
		Color foreground = Primary ? Theme.ButtonForeground : Foreground;
		PaintContents(painter, Enabled ? foreground : foreground.WithAlpha(foreground.A * 0.5f));
	}
}
