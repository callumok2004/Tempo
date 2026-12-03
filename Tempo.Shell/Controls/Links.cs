using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public static class Navigator
{
	public static Action<string>? Open { get; set; }

	public static bool CanOpen(string? uri) => uri is { Length: > 0 } && (uri.StartsWith("spotify:artist:", StringComparison.Ordinal) || uri.StartsWith("spotify:album:", StringComparison.Ordinal) || uri.StartsWith("spotify:playlist:", StringComparison.Ordinal) || uri.StartsWith("spotify:user:", StringComparison.Ordinal) || uri.StartsWith("spotify:track:", StringComparison.Ordinal) || uri.Contains(":collection", StringComparison.Ordinal));
}

public sealed class Links(Panel owner)
{
	private readonly List<(string Uri, float X, float Y, float W, float H)> _targets = [];
	private int _hovered = -1;
	private int _pressed = -1;

	public bool IsHovering => _hovered >= 0;

	public void Clear() => _targets.Clear();

	public float Draw(IPainter painter, ITextFont font, ReadOnlySpan<char> text, string? uri, float x, float top, float height, Color color) {
		float width = font.Measure(text);
		Services.Draw.Text(painter, font, text, x, top, height, color);

		if (!Navigator.CanOpen(uri)) return width;

		bool hover = _hovered == _targets.Count;
		_targets.Add((uri!, x - owner.ScreenX, top - owner.ScreenY, width, height));

		if (hover) painter.FillRectangle(x, top + (height / 2f) + (font.GetLineHeight() / 2f) - Panel.Scale, width, Panel.Scale, color);

		return width;
	}

	public float DrawList(IPainter painter, ITextFont font, string[] names, string[] uris, string fallback, float x, float top, float height, Color color) {
		if (names.Length == 0) {
			Services.Draw.Text(painter, font, fallback, x, top, height, color);
			return font.Measure(fallback);
		}

		float start = x;

		for (int i = 0; i < names.Length; i++) {
			if (i > 0) {
				Services.Draw.Text(painter, font, ", ", x, top, height, color);
				x += font.Measure(", ");
			}

			x += Draw(painter, font, names[i], i < uris.Length ? uris[i] : null, x, top, height, color);
		}

		return x - start;
	}

	public string? At(float x, float y) {
		for (int i = _targets.Count - 1; i >= 0; i--) {
			(string uri, float tx, float ty, float tw, float th) = _targets[i];

			if (x >= tx && x <= tx + tw && y >= ty && y <= ty + th) return uri;
		}

		return null;
	}

	private int IndexAt(float x, float y) {
		for (int i = _targets.Count - 1; i >= 0; i--) {
			(_, float tx, float ty, float tw, float th) = _targets[i];

			if (x >= tx && x <= tx + tw && y >= ty && y <= ty + th) return i;
		}

		return -1;
	}

	public bool Hover(float x, float y) {
		int index = IndexAt(x, y);

		if (index == _hovered) return false;

		_hovered = index;
		owner.Repaint();
		return true;
	}

	public void Exit() {
		if (_hovered < 0) return;

		_hovered = -1;
		owner.Repaint();
	}

	public bool Press(float x, float y) {
		_pressed = IndexAt(x, y);
		return _pressed >= 0;
	}

	public bool Release(float x, float y) {
		int index = IndexAt(x, y);
		bool hit = _pressed >= 0 && index == _pressed;
		_pressed = -1;

		if (!hit) return false;

		Navigator.Open?.Invoke(_targets[index].Uri);
		return true;
	}
}
