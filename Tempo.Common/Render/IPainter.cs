using Tempo.Core;
using Tempo.Theming;

namespace Tempo.Common.Render;

public interface IVectorIcon
{
	Theming.Color GetDominantColor();
}

public interface IImage
{
	int GetWidth();
	int GetHeight();

	int GetSourceWidth() => GetWidth();
	int GetSourceHeight() => GetHeight();
}

public interface IAnimatedImage : IImage
{
	int CurrentDelay { get; }

	void Advance();
}

public interface IShaderImage : IImage
{
	void Render(ReadOnlySpan<float> constants);
}

public interface IPainter
{
	PixelRect GetDamage();
	void BeginFrame(PixelRect damage);
	void EndFrame();

	bool NeedsPaint(float x, float y, float width, float height);

	ITextFont GetUi();
	ITextFont GetUiStrong();
	ITextFont GetUiSmall();

	ITextFont GetUiDescription();

	ITextFont GetUi(float size, bool strong = false);

	void FillRectangle(float x, float y, float width, float height, Color color);
	void FillRoundedRectangle(float x, float y, float width, float height, float radius, Color color);
	void StrokeRoundedRectangle(float x, float y, float width, float height, float radius, float thickness, Color color);
	void FillCircle(float centreX, float centreY, float radius, Color color);
	void FillTriangle(float x0, float y0, float x1, float y1, float x2, float y2, Color color);
	void FillPolygon(ReadOnlySpan<System.Numerics.Vector2> points, Color color);
	void FillPolygon(ReadOnlySpan<System.Numerics.Vector2> points, float top, float bottom, Color from, Color to);
	void StrokePolyline(ReadOnlySpan<System.Numerics.Vector2> points, float thickness, Color color);

	void DrawVerticalLine(float x, float top, float bottom, Color color);
	void DrawHorizontalLine(float y, float left, float right, Color color);
	void StrokeLine(float x0, float y0, float x1, float y1, float thickness, Color color);

	void DrawChevron(float centreX, float centreY, float size, bool pointingDown, Color color);
	void DrawCross(float centreX, float centreY, float size, Color color);

	void DrawIcon(Codicon icon, float centreX, float centreY, float size, Color color);
	void DrawVectorIcon(IVectorIcon icon, float centreX, float centreY, float size, Color? tint = null);
	void DrawImage(IImage image, float centreX, float centreY, float size);
	void DrawImage(IImage image, float x, float y, float width, float height, bool pixelated);
	void DrawRoundedImage(IImage image, float x, float y, float width, float height, float radius, float imageX, float imageY, float imageWidth, float imageHeight);
	void DrawPixels(PixelBuffer pixels, float x, float y);

	void DrawPixels(PixelBuffer pixels, float x, float y, float width, float height, float opacity);

	byte[]? RasterizeGlyphs(string family, float size, ReadOnlySpan<char> characters, int cellWidth, int cellHeight);

	void DrawText(ITextFont font, ReadOnlySpan<char> text, float x, float baselineY, Color color);

	void PushClip(float x, float y, float width, float height);

	void ClearRectangle(float x, float y, float width, float height);
	void PopClip();
	void UnwindClips();

	void PushRoundedClip(float x, float y, float width, float height, float radius);
	void PopRoundedClip();
}
