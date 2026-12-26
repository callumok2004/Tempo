using System.Numerics;

using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class EqualizerPanel : Panel
{
	public const float Height = GraphHeight + (Inset * 2f);

	private const float GraphHeight = 200f;
	private const float Inset = 55f;
	private const float ColumnWidth = 60f;
	private const float NarrowWidth = 280f;
	private const float Headroom = 3f;
	private const float Range = (AudioSettings.MaxGain + Headroom) * 2f;
	private const float Tension = 0.6f;
	private const int Segments = 16;
	private const float AnimationSeconds = 0.3f;

	private static readonly int Bands = AudioSettings.BandNames.Length;

	private readonly float[] _shown = new float[Bands];
	private readonly float[] _from = new float[Bands];
	private readonly float[] _target = new float[Bands];
	private float _elapsed;
	private int _dragging = -1;
	private bool _seeded;

	public Action<int, float>? Changed { get; set; }

	public void SetGains(AudioSettings audio) {
		if (_dragging >= 0) return;

		bool same = _seeded;

		for (int i = 0; i < Bands; i++) {
			float gain = audio.GetGain(i);
			same &= gain == _target[i];
			_target[i] = gain;
		}

		if (same) return;

		if (!_seeded) {
			_seeded = true;
			_target.CopyTo(_shown, 0);
			Repaint();
			return;
		}

		_shown.CopyTo(_from, 0);
		_elapsed = 0f;
		SetThinking(true);
	}

	public override void OnThink(float deltaSeconds) {
		_elapsed += deltaSeconds;
		float progress = MathF.Min(1f, _elapsed / AnimationSeconds) * 2f;
		float eased = progress < 1f ? MathF.Pow(progress, 3f) / 2f : (MathF.Pow(progress - 2f, 3f) + 2f) / 2f;

		for (int i = 0; i < Bands; i++) _shown[i] = _from[i] + ((_target[i] - _from[i]) * eased);

		if (_elapsed >= AnimationSeconds) Settle();

		Repaint();
	}

	private void Settle() {
		SetThinking(false);
		_target.CopyTo(_shown, 0);
	}

	private float Column => (Wide - (Inset * 2f * Scale)) / Bands;

	private int BandAt(float x, float y) {
		float scale = Scale;
		float top = Inset * scale;

		if (y < top || y > top + (GraphHeight * scale)) return -1;

		float column = Column;
		int band = (int)MathF.Floor((x - top) / column);

		if (band < 0 || band >= Bands) return -1;

		return MathF.Abs(x - top - ((band + 0.5f) * column)) <= ColumnWidth * scale / 2f ? band : -1;
	}

	private void Drag(float y) {
		float position = (y - (Inset * Scale)) / (GraphHeight * Scale);
		_shown[_dragging] = Math.Clamp(MathF.Round(((0.5f - position) * Range), 1) + 0f, -AudioSettings.MaxGain, AudioSettings.MaxGain);
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left || !Enabled) return false;

		int band = BandAt(x, y);

		if (band < 0) return false;

		Settle();
		_dragging = band;
		Ui?.SetMouseCapture(this);
		Drag(y);
		return true;
	}

	public override void OnCursorMoved(float x, float y) {
		if (_dragging >= 0) Drag(y);
		else Cursor = BandAt(x, y) >= 0 ? CursorCode.SizeNorthSouth : CursorCode.Arrow;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (_dragging < 0) return false;

		Drag(y);
		int band = _dragging;
		_dragging = -1;
		_target[band] = _shown[band];
		Ui?.SetMouseCapture(null);
		Changed?.Invoke(band, _shown[band]);
		return true;
	}

	public override void OnMouseCaptureLost() {
		if (_dragging < 0) return;

		_dragging = -1;
		_target.CopyTo(_shown, 0);
		Repaint();
	}

	private static Vector2 Sample(Vector2 before, Vector2 start, Vector2 end, Vector2 after, float t) {
		float square = t * t;
		float cube = square * t;
		return (((2f * cube) - (3f * square) + 1f) * start) + (((3f * square) - (2f * cube)) * end) + ((cube - (2f * square) + t) * Tension * (end - before)) + ((cube - square) * Tension * (after - start));
	}

	public override void Paint(IPainter painter) {
		float scale = Scale;
		float left = ScreenX + (Inset * scale);
		float top = ScreenY + (Inset * scale);
		float width = Wide - (Inset * 2f * scale);
		float height = GraphHeight * scale;
		float bottom = top + height;
		float column = Column;
		float line = 20f * scale;

		Span<Vector2> points = stackalloc Vector2[Bands];

		for (int i = 0; i < Bands; i++) points[i] = new Vector2(left + ((i + 0.5f) * column), bottom - ((_shown[i] + AudioSettings.MaxGain + Headroom) / Range * height));

		int count = (Bands - 1) * (Segments + 1);
		Span<Vector2> curve = stackalloc Vector2[count + 2];

		for (int i = 0; i < Bands - 1; i++)
			for (int step = 0; step <= Segments; step++) curve[(i * (Segments + 1)) + step] = Sample(points[Math.Max(0, i - 1)], points[i], points[i + 1], points[Math.Min(Bands - 1, i + 2)], step / (float)Segments);

		curve[count] = new Vector2(points[^1].X, bottom);
		curve[count + 1] = new Vector2(points[0].X, bottom);
		painter.FillPolygon(curve, top, bottom, Theme.Accent, Theme.Accent.WithAlpha(0f));
		painter.StrokePolyline(curve[..count], 4f * scale, Theme.Accent);

		foreach (Vector2 point in points) painter.FillCircle(point.X, point.Y, 4f * scale, Theme.Foreground);

		Color grid = Theme.Foreground.WithAlpha(0.1f);
		painter.FillRectangle(left, top + (height / 2f), width, scale, grid);
		ITextFont font = painter.GetUi(14f, strong: true);
		Draw.Text(painter, font, "+12dB", left - (50f * scale), top - (10f * scale), line, Theme.Foreground);
		Draw.Text(painter, font, "-12dB", left - (50f * scale), bottom - (10f * scale), line, Theme.Foreground);

		for (int i = 0; i < Bands; i++) {
			string name = AudioSettings.BandNames[i];
			float drop = width < NarrowWidth * scale && i % 2 == 1 ? 36f : 20f;
			painter.FillRectangle(points[i].X, top, scale, height, grid);
			Draw.Text(painter, font, name, points[i].X - (font.Measure(name) / 2f), bottom + (drop * scale), line, Theme.Foreground);
		}
	}
}
