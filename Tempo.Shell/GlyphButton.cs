using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell;

public sealed class GlyphButton(string icon, float iconSize, Action? clicked = null) : Panel
{
	private bool _pressed;

	public string Icon { get; set; } = icon;

	public Color Foreground { get; set; } = Theme.DescriptionForeground;

	public Color? Fill { get; set; }

	public Color FillForeground { get; set; } = Theme.WindowBackground;

	public bool Active { get; set; }

	public override void OnCursorEntered() => Repaint();

	public override void OnCursorExited() {
		_pressed = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return false;

		_pressed = true;
		Repaint();
		return true;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (button != MouseButton.Left || !_pressed) return false;

		_pressed = false;
		Repaint();

		if (x >= 0f && y >= 0f && x < Wide && y < Tall) clicked?.Invoke();

		return true;
	}

	public override void Paint(IPainter painter) {
		float centreX = ScreenX + (Wide / 2f);
		float centreY = ScreenY + (Tall / 2f);
		float radius = MathF.Min(Wide, Tall) / 2f;

		if (Fill is { } fill) {
			float grow = IsCursorOver && !_pressed ? 1.04f : 1f;
			painter.FillCircle(centreX, centreY, radius * grow, fill);
			Draw.Icon(painter, Icon, centreX, centreY, iconSize * Scale, FillForeground);
			return;
		}

		if (IsCursorOver) painter.FillCircle(centreX, centreY, radius, _pressed ? Theme.PressedOverlay.Over(Theme.HoverOverlay) : Theme.HoverOverlay);

		Color color = Active ? Theme.Accent : IsCursorOver ? Theme.Foreground : Foreground;
		Draw.Icon(painter, Icon, centreX, centreY, iconSize * Scale, color);
	}
}
