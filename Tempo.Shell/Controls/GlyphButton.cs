using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class GlyphButton : Panel
{
	private bool _pressed;

	public GlyphButton(string icon, float iconSize, Action? clicked = null) {
		Icon = icon;
		IconSize = iconSize;
		Clicked = clicked;
		Cursor = CursorCode.Hand;
	}

	public Action? Clicked { get; set; }

	public float IconSize { get; set; }

	public string Icon { get; set; }

	public Func<string>? IconSource { get; set; }

	public Func<bool>? ActiveSource { get; set; }

	public Func<bool>? ShowWhen { get; set; }

	public Action? HoverChanged { get; set; }

	public Color Foreground { get; set; } = Theme.DescriptionForeground;

	public Color? Fill { get; set; }

	public Color FillForeground { get; set; } = Theme.WindowBackground;

	public bool Active { get; set; }

	public string? Tip { get; set; }

	public float? FillRadius { get; init; }

	public float? FillHoverRadius { get; init; }

	public override void OnCursorEntered() {
		Tooltip.Hover(this, Tip);
		HoverChanged?.Invoke();
		Repaint();
	}

	public override void OnCursorExited() {
		Tooltip.Leave(this);
		_pressed = false;
		HoverChanged?.Invoke();
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return false;

		_pressed = true;
		Tooltip.Leave(this);
		Repaint();
		return true;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (button != MouseButton.Left || !_pressed) return false;

		_pressed = false;
		Repaint();

		if (x >= 0f && y >= 0f && x < Wide && y < Tall) Clicked?.Invoke();

		return true;
	}

	public override void Paint(IPainter painter) {
		if (ShowWhen?.Invoke() == false) return;

		if (IconSource is { } iconSource) Icon = iconSource();

		if (ActiveSource is { } activeSource) Active = activeSource();

		float centreX = ScreenX + (Wide / 2f);
		float centreY = ScreenY + (Tall / 2f);
		float radius = MathF.Min(Wide, Tall) / 2f;

		if (Fill is { } squareFill && FillRadius is { } corner) {
			float rounded = (IsCursorOver && FillHoverRadius is { } hover ? hover : corner) * Scale;
			painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, rounded, squareFill);

			if (IsCursorOver) painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, rounded, _pressed ? Theme.PressedOverlay : Theme.HoverOverlay);
			painter.StrokeRoundedRectangle(ScreenX + (0.5f * Scale), ScreenY + (0.5f * Scale), Wide - Scale, Tall - Scale, rounded, Scale, IsCursorOver ? Theme.CardBorderHover : Theme.CardBorder);
			Draw.Icon(painter, Icon, centreX, centreY, IconSize * Scale, FillForeground);
			return;
		}

		if (Fill is { } fill) {
			float grow = _pressed ? 0.96f : IsCursorOver ? 1.04f : 1f;
			painter.FillCircle(centreX, centreY, radius * grow, fill);

			if (_pressed || IsCursorOver) painter.FillCircle(centreX, centreY, radius * grow, _pressed ? Theme.PressedOverlay : Theme.HoverOverlay);
			Draw.Icon(painter, Icon, centreX, centreY, IconSize * Scale, FillForeground);
			return;
		}

		if (IsCursorOver) painter.FillCircle(centreX, centreY, radius, _pressed ? Theme.PressedOverlay : Theme.HoverOverlay);

		Color color = Active ? Theme.Accent : IsCursorOver ? Theme.Foreground : Foreground;
		Draw.Icon(painter, Icon, centreX, centreY, IconSize * Scale, color);
	}
}
