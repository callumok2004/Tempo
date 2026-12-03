using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class Scrollbar(Panel owner)
{
	private const float Width = 6f;
	private const float HitWidth = 14f;
	private const float Margin = 3f;
	private const float MinimumThumb = 32f;

	private float _content;
	private float _top;
	private float _grab;
	private bool _dragging;

	public bool Dragging => _dragging;

	private (float Track, float Thumb, float Viewport) Metrics() {
		float scale = Panel.Scale;
		float viewport = owner.Tall - _top;
		float track = viewport - (Margin * 2f * scale);
		float thumb = MathF.Max(MinimumThumb * scale, track * (viewport / MathF.Max(1f, _content)));
		return (track, thumb, viewport);
	}

	public void Draw(IPainter painter, float scroll, float content, float top = 0f, bool always = false) {
		_content = content;
		_top = top;
		(float track, float thumb, float viewport) = Metrics();

		if (content <= viewport + 1f || (!always && !owner.IsCursorOver && !_dragging)) return;

		float scale = Panel.Scale;
		float ratio = Math.Clamp(scroll / MathF.Max(1f, content - viewport), 0f, 1f);
		float x = owner.ScreenX + owner.Wide - ((Width + Margin) * scale);
		float y = owner.ScreenY + top + (Margin * scale) + ((track - thumb) * ratio);

		painter.FillRoundedRectangle(x, y, Width * scale, thumb, (Width / 2f) * scale, Theme.Foreground.WithAlpha(_dragging ? 0.5f : 0.3f));
	}

	public bool Press(float x, float y, float scroll, out float next) {
		next = scroll;
		(float track, float thumb, float viewport) = Metrics();
		float scale = Panel.Scale;

		if (_content <= viewport + 1f || x < owner.Wide - (HitWidth * scale) || y < _top) return false;

		float ratio = Math.Clamp(scroll / MathF.Max(1f, _content - viewport), 0f, 1f);
		float thumbY = _top + (Margin * scale) + ((track - thumb) * ratio);
		_grab = y >= thumbY && y <= thumbY + thumb ? y - thumbY : thumb / 2f;
		_dragging = true;
		Panel.Ui?.SetMouseCapture(owner);
		next = Move(y);
		return true;
	}

	public float Move(float y) {
		(float track, float thumb, float viewport) = Metrics();
		float travel = MathF.Max(1f, track - thumb);
		float ratio = Math.Clamp((y - _top - (Margin * Panel.Scale) - _grab) / travel, 0f, 1f);
		owner.Repaint();
		return ratio * MathF.Max(0f, _content - viewport);
	}

	public bool Release() {
		if (!_dragging) return false;

		_dragging = false;
		Panel.Ui?.SetMouseCapture(null);
		owner.Repaint();
		return true;
	}
}
