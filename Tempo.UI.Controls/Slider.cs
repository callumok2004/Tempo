using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.UI.Controls;

public sealed class Slider : Panel
{
	private bool _dragging;
	private float _dragValue;

	public Slider() => Cursor = CursorCode.Hand;

	public float Value {
		get;
		set {
			if (field == value) return;

			field = value;
			Repaint();
		}
	}

	public Func<float>? Source { get; set; }

	public float BarHeight { get; set; } = 12f;

	public float BarRadius { get; set; } = 2f;

	public bool Live { get; set; }

	public Action<float>? Changing { get; set; }

	public Action<float>? Changed { get; set; }

	public Func<float, float, float>? Wheel { get; set; }

	public bool Dragging => _dragging;

	public float DisplayValue => _dragging ? _dragValue : Source?.Invoke() ?? Value;

	public override void OnCursorEntered() => Repaint();

	public override void OnCursorExited() => Repaint();

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left || !Enabled) return false;

		_dragging = true;
		Ui?.SetMouseCapture(this);
		Update(x);
		return true;
	}

	public override void OnCursorMoved(float x, float y) {
		if (_dragging) Update(x);
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (!_dragging) return false;

		Update(x);
		_dragging = false;
		Ui?.SetMouseCapture(null);
		Value = _dragValue;
		Changed?.Invoke(_dragValue);
		Repaint();
		return true;
	}

	public override void OnMouseCaptureLost() {
		if (!_dragging) return;

		_dragging = false;
		Repaint();
	}

	public override bool OnMouseWheeled(int delta, float x, float y) {
		if (Wheel is not { } wheel) return base.OnMouseWheeled(delta, x, y);

		float next = Math.Clamp(wheel(DisplayValue, delta), 0f, 1f);
		Value = next;
		Changed?.Invoke(next);
		return true;
	}

	private void Update(float x) {
		float inset = 6f * Scale;
		_dragValue = Math.Clamp((x - inset) / MathF.Max(1f, Wide - (inset * 2f)), 0f, 1f);

		if (Live) Changing?.Invoke(_dragValue);

		Repaint();
	}

	public override void Paint(IPainter painter) {
		float scale = Scale;
		float inset = 6f * scale;
		float x = ScreenX + inset;
		float width = Wide - (inset * 2f);
		float height = BarHeight * scale;
		float centreY = ScreenY + (Tall / 2f);
		float top = centreY - (height / 2f);
		float radius = BarRadius * scale;
		float value = DisplayValue;
		bool hot = Enabled && (IsCursorOver || _dragging);

		painter.FillRoundedRectangle(x, top, width, height, radius, Theme.SliderTrack);

		if (value > 0f) painter.FillRoundedRectangle(x, top, MathF.Max(height, width * value), height, radius, hot ? Theme.Accent : Theme.SliderFill);

		if (hot) painter.FillCircle(x + (width * value), centreY, (_dragging ? 7f : 6f) * scale, Theme.Foreground);
	}
}
