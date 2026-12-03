using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Core.Native;
using Tempo.Theming;

namespace Tempo.Shell.Chrome;

public sealed class ResourceMeter(Action clicked) : Panel
{
	private ResourceUsage? _usage;
	private bool _pressed;

	public ResourceUsage? Usage {
		get => _usage;
		set {
			_usage = value;
			Repaint();
		}
	}

	public float PreferredWidth(IFontSet fonts) => fonts.GetUi(12f).Measure("100.0%  0000 MB") + (28f * Scale);

	public override void OnCursorEntered() {
		Cursor = CursorCode.Hand;
		Repaint();
	}

	public override void OnCursorExited() {
		_pressed = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		_pressed = button == MouseButton.Left;
		Repaint();
		return true;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		bool fire = _pressed && x >= 0f && y >= 0f && x < Wide && y < Tall;
		_pressed = false;
		Repaint();

		if (fire) clicked();

		return true;
	}

	public override void Paint(IPainter painter) {
		if (_usage is not { } usage) return;

		float scale = Scale;

		if (IsCursorOver) painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, Tall / 2f, _pressed ? Theme.PressedOverlay.Over(Theme.HoverOverlay) : Theme.HoverOverlay);

		Span<char> buffer = stackalloc char[32];
		usage.CpuPercent.TryFormat(buffer, out int written, "F1");
		"%  ".CopyTo(buffer[written..]);
		written += 3;

		double megabytes = usage.MemoryBytes / (1024.0 * 1024.0);
		bool gigabytes = megabytes >= 1024;
		(gigabytes ? megabytes / 1024 : Math.Round(megabytes)).TryFormat(buffer[written..], out int digits, gigabytes ? "F2" : "F0");
		written += digits;
		(gigabytes ? " GB" : " MB").CopyTo(buffer[written..]);
		written += 3;

		ITextFont font = painter.GetUi(12f);
		ReadOnlySpan<char> text = buffer[..written];
		Draw.Text(painter, font, text, ScreenX + ((Wide - font.Measure(text)) / 2f), ScreenY, Tall, IsCursorOver ? Theme.Foreground : Theme.DescriptionForeground);
	}
}
