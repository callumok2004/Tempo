using Tempo.Common.Render;
using Tempo.Theming;

namespace Tempo.Shell.Services;

public static class Draw
{
	public static void Icon(IPainter painter, string name, float centreX, float centreY, float size, Color color) {
		if (Renders.LoadIcon(name) is { } icon) painter.DrawVectorIcon(icon, centreX, centreY, size, color);
	}

	public static void Text(IPainter painter, ITextFont font, ReadOnlySpan<char> text, float x, float top, float height, Color color) =>
		painter.DrawText(font, text, x, top + ((height - font.GetLineHeight()) / 2f) + font.GetBaseline(), color);

	public static void Card(IPainter painter, float x, float y, float width, float height, float scale) {
		painter.FillRoundedRectangle(x, y, width, height, Lucid.Radius * scale, Theme.CardBackground);
		painter.StrokeRoundedRectangle(x + 0.5f, y + 0.5f, width - 1f, height - 1f, Lucid.Radius * scale, Lucid.BorderThickness * scale, Theme.CardBorder);
	}

	public static void Chevron(IPainter painter, float centreX, float centreY, float scale, bool up) => painter.FillTriangle(centreX - (4f * scale), centreY + (up ? 2f : -2f) * scale, centreX + (4f * scale), centreY + (up ? 2f : -2f) * scale, centreX, centreY + (up ? -3f : 3f) * scale, Theme.Accent);
}
