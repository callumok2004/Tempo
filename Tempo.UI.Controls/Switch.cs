using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.UI.Controls;

public sealed class Switch : Panel
{
	public const float Width = 40f;
	public const float Height = 22f;

	private bool _pressed;

	public Switch() {
		MouseInputEnabled = true;
		Cursor = CursorCode.Hand;
	}

	public Action<bool>? Changed { get; set; }

	public bool Checked {
		get;
		set {
			if (field == value) return;

			field = value;
			Repaint();
		}
	}

	public override void OnCursorEntered() => Repaint();

	public override void OnCursorExited() {
		_pressed = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left || !Enabled) return true;

		_pressed = true;
		Repaint();
		return true;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (!_pressed) return true;

		_pressed = false;
		Repaint();

		if (x < 0f || y < 0f || x >= Wide || y >= Tall) return true;

		Checked = !Checked;
		Changed?.Invoke(Checked);
		return true;
	}

	public override void Paint(IPainter painter) {
		float scale = Scale;
		float width = Width * scale;
		float tall = Height * scale;
		float x = ScreenX + ((Wide - width) / 2f);
		float y = ScreenY + ((Tall - tall) / 2f);
		Color track = Checked ? Theme.Accent : Theme.SliderTrack;

		if (!Enabled) track = track.WithAlpha(track.A * 0.5f);
		else if (_pressed && IsCursorOver) track = Theme.PressedOverlay.Over(track);
		else if (IsCursorOver) track = Theme.HoverOverlay.Over(track);

		float knob = (tall / 2f) - (3f * scale) + (Enabled && IsCursorOver ? scale : 0f);
		painter.FillRoundedRectangle(x, y, width, tall, tall / 2f, track);
		painter.FillCircle(x + (Checked ? width - (tall / 2f) : tall / 2f), y + (tall / 2f), knob, Checked ? Theme.ButtonForeground : Theme.Foreground);
	}
}
