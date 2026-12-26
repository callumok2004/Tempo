using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Core;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Controls;

public sealed class ZoomPanel : Panel
{
	public const float Height = 293f;

	private const float PaddingX = 48f;
	private const float PaddingY = 36f;
	private const float PreviewWidth = 78f;
	private const float PreviewHeight = 59f;
	private const float FrameInset = 3f;
	private const float FrameWidth = PreviewWidth + (FrameInset * 2f);
	private const float FrameHeight = PreviewHeight + (FrameInset * 2f);
	private const float RadioTop = 153f;
	private const float RadioSize = 16f;
	private const float RadioInset = 24f;
	private const float RadioWidth = 24f;

	private readonly record struct Tiles(int Columns, int Rows, float X, float Y, float Width, float Height, float StepX, float StepY, float Radius);

	private readonly record struct Preview(string Name, float Factor, Tiles Shortcuts, Tiles Cards);

	private static readonly Preview[] Previews = [
		new("Dense", 0.7f, new Tiles(4, 2, 1f, 2f, 18.2f, 4f, 19.2f, 5f, 1f), new Tiles(5, 4, 1f, 13f, 14.4f, 12.4f, 15.4f, 13.4f, 2f)),
		new("Default", 1f, new Tiles(4, 2, 2f, 2f, 17f, 6f, 19f, 8f, 1f), new Tiles(4, 2, 2f, 22f, 17f, 19f, 19f, 20.33f, 2f)),
		new("Spacious", 1.3f, new Tiles(2, 4, 3f, 3f, 34.5f, 4.5f, 37.5f, 7.5f, 1f), new Tiles(3, 1, 3f, 37f, 22f, 23f, 25f, 0f, 2f)),
	];

	private readonly PillButton _reset = new("Reset", static () => Settings.Current.ResetZoom()) { Outline = true };
	private int _hover = -1;
	private int _pressed = -1;

	public ZoomPanel() => AddChild(_reset);

	public override void PerformLayout() {
		float height = 32f * Scale;
		_reset.Place(Wide - (PaddingX * Scale) - _reset.Measure(), Tall - (PaddingY * Scale) - height, height);
	}

	private float FrameLeft(int index) => (PaddingX * Scale) + (index * (Wide - (((PaddingX * 2f) + FrameWidth) * Scale)) / (Previews.Length - 1));

	private float RadioCentre(int index) => ((PaddingX + RadioInset + (RadioWidth / 2f)) * Scale) + (index * (Wide - (((PaddingX + RadioInset) * 2f) + RadioWidth) * Scale) / (Settings.ZoomFactors.Length - 1));

	private int HitTest(float x, float y) {
		float scale = Scale;

		if (y >= PaddingY * scale && y < (RadioTop - 16f) * scale) {
			for (int i = 0; i < Previews.Length; i++) {
				float left = FrameLeft(i);

				if (x >= left && x < left + (FrameWidth * scale)) return Array.IndexOf(Settings.ZoomFactors, Previews[i].Factor) + Settings.ZoomFactors.Length;
			}
		}

		if (y >= (RadioTop - 6f) * scale && y < (RadioTop + 44f) * scale) {
			for (int i = 0; i < Settings.ZoomFactors.Length; i++)
				if (MathF.Abs(x - RadioCentre(i)) <= 18f * scale) return i;
		}

		return -1;
	}

	private void Hover(int index) {
		Cursor = index >= 0 ? CursorCode.Hand : CursorCode.Arrow;

		if (index == _hover) return;

		_hover = index;
		Repaint();
	}

	public override void OnCursorMoved(float x, float y) => Hover(HitTest(x, y));

	public override void OnCursorExited() {
		_pressed = -1;
		Hover(-1);
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return false;

		_pressed = HitTest(x, y);
		return _pressed >= 0;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (_pressed < 0) return false;

		int index = _pressed;
		_pressed = -1;

		if (HitTest(x, y) == index) Settings.Current.SetZoomFactor(Settings.ZoomFactors[index % Settings.ZoomFactors.Length]);

		Repaint();
		return true;
	}

	private static void Fill(IPainter painter, Tiles tiles, float left, float top, float scale, Color color) {
		for (int row = 0; row < tiles.Rows; row++)
			for (int column = 0; column < tiles.Columns; column++) painter.FillRoundedRectangle(left + ((tiles.X + (column * tiles.StepX)) * scale), top + ((tiles.Y + (row * tiles.StepY)) * scale), tiles.Width * scale, tiles.Height * scale, tiles.Radius * scale, color);
	}

	public override void Paint(IPainter painter) {
		float scale = Scale;
		float selected = Settings.Current.NearestZoomFactor;
		ITextFont font = painter.GetUi(14f);
		float line = 20f * scale;

		painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, Lucid.Radius * scale, Theme.InputBackground);

		for (int i = 0; i < Previews.Length; i++) {
			Preview preview = Previews[i];
			bool active = preview.Factor == selected;
			bool hot = _hover >= Settings.ZoomFactors.Length && Settings.ZoomFactors[_hover - Settings.ZoomFactors.Length] == preview.Factor;
			float left = ScreenX + FrameLeft(i);
			float top = ScreenY + (PaddingY * scale);
			float innerLeft = left + (FrameInset * scale);
			float innerTop = top + (FrameInset * scale);
			Color tiles = active ? Theme.Accent : hot ? Theme.DescriptionForeground : Theme.DisabledForeground;

			painter.StrokeRoundedRectangle(left + (0.5f * scale), top + (0.5f * scale), (FrameWidth - 1f) * scale, (FrameHeight - 1f) * scale, 2f * scale, scale, active || hot ? Theme.Foreground : Theme.DescriptionForeground);
			painter.PushClip(innerLeft, innerTop, PreviewWidth * scale, PreviewHeight * scale);
			painter.FillRoundedRectangle(innerLeft, innerTop, PreviewWidth * scale, PreviewHeight * scale, 2f * scale, Theme.WindowBackground);
			Fill(painter, preview.Shortcuts, innerLeft, innerTop, scale, tiles);
			Fill(painter, preview.Cards, innerLeft, innerTop, scale, tiles);
			painter.PopClip();
			Draw.Text(painter, font, preview.Name, left + (((FrameWidth * scale) - font.Measure(preview.Name)) / 2f), top + ((FrameHeight + 16f) * scale), line, Theme.Foreground);
		}

		float centreY = ScreenY + ((RadioTop + (RadioSize / 2f)) * scale);
		float radius = RadioSize / 2f * scale;
		Span<char> buffer = stackalloc char[8];

		for (int i = 0; i < Settings.ZoomFactors.Length; i++) {
			float centreX = ScreenX + RadioCentre(i);
			float factor = Settings.ZoomFactors[i];

			if (i > 0) painter.FillRectangle(ScreenX + RadioCentre(i - 1) + (RadioWidth / 2f * scale), centreY - (0.5f * scale), RadioCentre(i) - RadioCentre(i - 1) - (RadioWidth * scale), scale, Theme.SliderTrack);

			if (factor == selected) {
				painter.FillCircle(centreX, centreY, radius, Theme.Accent);
				painter.FillCircle(centreX, centreY, radius / 2f, Theme.WindowBackground);
			}
			else painter.StrokeRoundedRectangle(centreX - radius + (0.5f * scale), centreY - radius + (0.5f * scale), (radius * 2f) - scale, (radius * 2f) - scale, radius, scale, _hover == i ? Theme.Accent : Theme.DescriptionForeground);

			buffer.TryWrite($"{MathF.Round(factor * 100f)}%", out int written);
			ReadOnlySpan<char> percent = buffer[..written];
			Draw.Text(painter, font, percent, centreX - (font.Measure(percent) / 2f), ScreenY + ((RadioTop + RadioSize + 8f) * scale), line, Theme.DescriptionForeground);
		}
	}
}
