using Tempo.Common.Render;
using Tempo.Common.UI;

namespace Tempo.Shell.Pages;

public abstract class ScrollPage : CardPanel
{
	private Scrollbar? _scrollbar;
	private float _content;
	private float _scroll;

	protected ScrollPage() : base(string.Empty) {
		ClipChildren = true;
		Canvas = new Canvas(this);
	}

	protected Canvas Canvas { get; }

	public Action<ShelfRequest>? ShowAll { get; set; }

	protected Scrollbar Bar => _scrollbar ??= new Scrollbar(this);

	protected float Scroll {
		get => _scroll;
		set {
			if (_scroll == value) return;

			_scroll = value;
			Refresh();
		}
	}

	protected virtual float WheelStep => 120f;

	protected virtual bool DrawsCard => true;

	protected virtual float ScrollbarTop => 0f;

	public void Refresh() {
		InvalidateLayout();
		Repaint();
	}

	public void ScrollToTop() {
		_scroll = 0f;
		Refresh();
	}

	public override void PaintBackground(IPainter painter) {
		if (DrawsCard) base.PaintBackground(painter);
	}

	public override void PerformLayout() {
		base.PerformLayout();
		Canvas.Clear();
		_content = Arrange(-_scroll) + _scroll;

		float limit = MathF.Max(0f, _content - Tall);

		if (_scroll <= limit) return;

		_scroll = limit;
		Canvas.Clear();
		_content = Arrange(-_scroll) + _scroll;
	}

	protected abstract float Arrange(float top);

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button == MouseButton.Left && Bar.Press(x, y, Scroll, out float next)) {
			Scroll = next;
			return true;
		}

		return OnPagePressed(button, x, y);
	}

	protected virtual bool OnPagePressed(MouseButton button, float x, float y) => false;

	public override void OnCursorMoved(float x, float y) {
		if (Bar.Dragging) Scroll = Bar.Move(y);
	}

	public override void OnCursorEntered() => Repaint();

	public override void OnCursorExited() => Repaint();

	public override bool OnMouseReleased(MouseButton button, float x, float y) => Bar.Release();

	public override bool OnMouseWheeled(int delta, float x, float y) {
		Scroll = Math.Clamp(Scroll - (delta / 120f * WheelStep * Scale), 0f, MathF.Max(0f, _content - Tall));
		return true;
	}

	public sealed override void Paint(IPainter painter) {
		painter.PushClip(ScreenX, ScreenY, Wide, Tall);
		Canvas.Replay(painter);
		painter.PopClip();
	}

	public override void PostChildPaint(IPainter painter) {
		painter.PushClip(ScreenX, ScreenY, Wide, Tall);
		Bar.Draw(painter, Scroll, _content, ScrollbarTop);
		painter.PopClip();
	}
}
