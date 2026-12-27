using D2D = Vortice.Direct2D1;
using DWrite = Vortice.DirectWrite;
using System.Numerics;

using Tempo.Common.Render;
using Tempo.Core;
using Tempo.Theming;

namespace Tempo.Render;

public sealed class Painter : IPainter, IDisposable
{
	private D2D.ID2D1DeviceContext _context = null!;
	private readonly D2D.ID2D1Factory1 _factory;
	private D2D.ID2D1SolidColorBrush _brush = null!;
	private D2D.ID2D1BitmapBrush1? _imageBrush;

	private readonly DWrite.GlyphRun _textRun = new() { IsSideways = false, BidiLevel = 0 };
	private readonly DWrite.GlyphRun _iconRun = new() { Indices = new ushort[1], Advances = new float[1], IsSideways = false, BidiLevel = 0 };

	private ushort[] _glyphIndices = new ushort[256];
	private float[] _glyphAdvances = new float[256];

	private readonly ushort[]?[] _indexCache = new ushort[257][];
	private readonly float[]?[] _advanceCache = new float[257][];

	private bool _disposed;

	private readonly FontSet _fonts;

	private readonly DWrite.IDWriteFactory _dwrite;

	public Painter(RenderDevice device, FontSet fonts) {
		_factory = device.Factory;
		_fonts = fonts;
		_dwrite = device.DWriteFactory;
		Attach(device);
	}

	public void Attach(RenderDevice device) {
		_brush?.Dispose();
		_imageBrush?.Dispose();
		_imageBrush = null;

		_context = device.Context;
		_brush = _context.CreateSolidColorBrush(new Vortice.Mathematics.Color4(1f, 1f, 1f, 1f));
		_brushColor = new Color(1f, 1f, 1f, 1f);
		_context.TextAntialiasMode = D2D.TextAntialiasMode.Cleartype;
	}

	public PixelRect Damage { get; private set; }

	public void BeginFrame(PixelRect damage) => Damage = damage;

	public bool NeedsPaint(float x, float y, float width, float height) =>
		Damage.Intersects(x, y, width, height);

	public TextFont Ui => _fonts.Ui;

	public TextFont UiStrong => _fonts.UiStrong;

	public TextFont UiSmall => _fonts.UiSmall;

	public IconFont Icons => _fonts.Icons;

	public PixelRect GetDamage() => Damage;

	public ITextFont GetUi(float size, bool strong = false) => _fonts.GetUi(size, strong);

	ITextFont IPainter.GetUiDescription() => _fonts.UiDescription;

	ITextFont IPainter.GetUi() => Ui;

	ITextFont IPainter.GetUiStrong() => UiStrong;

	ITextFont IPainter.GetUiSmall() => UiSmall;

	void IPainter.DrawVectorIcon(IVectorIcon icon, float centreX, float centreY, float size, Color? tint) =>
		DrawVectorIcon((VectorIcon)icon, centreX, centreY, size, tint);

	void IPainter.DrawImage(IImage image, float centreX, float centreY, float size) =>
		DrawImage((Image)image, centreX, centreY, size);

	void IPainter.DrawImage(IImage image, float x, float y, float width, float height, bool pixelated) {
		if (image is SvgImage svg) {
			svg.Draw(_context, x, y, width, height);
			return;
		}

		if (BitmapOf(image) is not { } bitmap) return;

		Vortice.Mathematics.Rect source = new(0f, 0f, image.GetWidth(), image.GetHeight());

		if (pixelated) {
			_context.DrawBitmap(bitmap, new Vortice.Mathematics.Rect(x, y, width, height), 1f, D2D.BitmapInterpolationMode.NearestNeighbor, source);
			return;
		}

		_context.DrawBitmap(bitmap, new Vortice.Mathematics.Rect(x, y, width, height), 1f, ScalingFor(image, width, height), source, null);
	}

	void IPainter.DrawRoundedImage(IImage image, float x, float y, float width, float height, float radius, float imageX, float imageY, float imageWidth, float imageHeight) {
		if (image is SvgImage svg) {
			PushRoundedClip(x, y, width, height, radius);
			svg.Draw(_context, imageX, imageY, imageWidth, imageHeight);
			PopRoundedClip();
			return;
		}

		if (BitmapOf(image) is not { } bitmap) return;

		_imageBrush ??= _context.CreateBitmapBrush(bitmap, new D2D.BitmapBrushProperties1(D2D.ExtendMode.Clamp, D2D.ExtendMode.Clamp, D2D.InterpolationMode.Linear), null);
		_imageBrush.Bitmap = bitmap;
		_imageBrush.InterpolationMode1 = ScalingFor(image, imageWidth, imageHeight);
		_imageBrush.Transform = Matrix3x2.CreateScale(imageWidth / image.GetWidth(), imageHeight / image.GetHeight()) * Matrix3x2.CreateTranslation(imageX, imageY);
		_context.FillRoundedRectangle(new D2D.RoundedRectangle { Rect = new Vortice.Mathematics.Rect(x, y, width, height), RadiusX = radius, RadiusY = radius }, _imageBrush);
	}

	private static D2D.ID2D1Bitmap? BitmapOf(IImage image) => image switch {
		Image raster => raster.Bitmap,
		AnimatedImage animated => animated.Bitmap,
		ShaderImage shader => shader.Bitmap,
		_ => null,
	};

	private static D2D.InterpolationMode ScalingFor(IImage image, float width, float height) => width < image.GetWidth() || height < image.GetHeight() ? D2D.InterpolationMode.HighQualityCubic : D2D.InterpolationMode.Linear;

	void IPainter.DrawText(ITextFont font, ReadOnlySpan<char> text, float x, float baselineY, Color color) =>
		DrawText((TextFont)font, text, x, baselineY, color);

	public void DrawVectorIcon(VectorIcon icon, float centreX, float centreY, float size, Color? tint = null) {
		icon.Draw(_context, _brush, centreX, centreY, size, tint);
		_brushColor = new Color(float.NaN, float.NaN, float.NaN, float.NaN);
	}

	public void DrawIcon(Codicon icon, float centreX, float centreY, float size, Color color) {
		if (!Icons.TryPlace(icon, centreX, centreY, size, out float emSize, out float originX,
			out float originY, out ushort glyph)) return;

		SetColor(color);

		_iconRun.FontFace = Icons.FontFace;
		_iconRun.FontEmSize = emSize;
		_iconRun.Indices![0] = glyph;

		_context.DrawGlyphRun(new Vector2(originX, originY), _iconRun, _brush, Vortice.DCommon.MeasuringMode.Natural);
	}

	public void FillRectangle(float x, float y, float width, float height, Color color) {
		SetColor(color);
		_context.FillRectangle(new Vortice.Mathematics.Rect(x, y, width, height), _brush);
	}

	public void DrawVerticalLine(float x, float top, float bottom, Color color) =>
		FillRectangle(MathF.Round(x), top, 1f, bottom - top, color);

	public void DrawHorizontalLine(float y, float left, float right, Color color) =>
		FillRectangle(left, MathF.Round(y), right - left, 1f, color);

	public void FillRoundedRectangle(float x, float y, float width, float height, float radius, Color color) {
		SetColor(color);
		_context.FillRoundedRectangle(
			new D2D.RoundedRectangle {
				Rect = new Vortice.Mathematics.Rect(x, y, width, height),
				RadiusX = radius,
				RadiusY = radius,
			},
			_brush);
	}

	public void StrokeRoundedRectangle(float x, float y, float width, float height, float radius,
		float thickness, Color color) {
		SetColor(color);
		_context.DrawRoundedRectangle(
			new D2D.RoundedRectangle {
				Rect = new Vortice.Mathematics.Rect(x, y, width, height),
				RadiusX = radius,
				RadiusY = radius,
			},
			_brush,
			thickness);
	}

	public void FillCircle(float centreX, float centreY, float radius, Color color) {
		SetColor(color);
		_context.FillEllipse(
			new D2D.Ellipse(new Vector2(centreX, centreY), radius, radius),
			_brush);
	}

	public void StrokeLine(float x0, float y0, float x1, float y1, float thickness, Color color) {
		SetColor(color);
		_context.DrawLine(new Vector2(x0, y0), new Vector2(x1, y1), _brush, thickness);
	}

	public void DrawChevron(float centreX, float centreY, float size, bool pointingDown, Color color) {
		float half = size / 2f;

		if (pointingDown) {
			StrokeLine(centreX - half, centreY - (half / 2f), centreX, centreY + (half / 2f), 1.5f, color);
			StrokeLine(centreX, centreY + (half / 2f), centreX + half, centreY - (half / 2f), 1.5f, color);
		}
		else {
			StrokeLine(centreX - (half / 2f), centreY - half, centreX + (half / 2f), centreY, 1.5f, color);
			StrokeLine(centreX + (half / 2f), centreY, centreX - (half / 2f), centreY + half, 1.5f, color);
		}
	}

	public void DrawCross(float centreX, float centreY, float size, Color color) {
		float half = size / 2f;
		StrokeLine(centreX - half, centreY - half, centreX + half, centreY + half, 1.4f, color);
		StrokeLine(centreX + half, centreY - half, centreX - half, centreY + half, 1.4f, color);
	}

	private Color _brushColor = new(1f, 1f, 1f, 1f);

	private void SetColor(Color color) {
		if (color.R == _brushColor.R && color.G == _brushColor.G && color.B == _brushColor.B && color.A == _brushColor.A) return;

		_brushColor = color;
		_brush.Color = new Vortice.Mathematics.Color4(color.R, color.G, color.B, color.A);
	}

	public void DrawText(TextFont font, ReadOnlySpan<char> text, float x, float baselineY, Color color) {
		if (text.IsEmpty) return;

		EnsureGlyphCapacity(text.Length);

		bool monospace = font.IsMonospace();
		float cellWidth = font.CellWidth;
		int face = -1;
		int count = 0;
		float runWidth = 0f;

		for (int i = 0; i < text.Length; i++) {
			char character = text[i];

			if (character < ' ') continue;

			bool pair = char.IsHighSurrogate(character) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
			(int glyphFace, ushort glyph, float advance) = pair ? font.GetGlyph(char.ConvertToUtf32(character, text[i + 1])) : font.GetGlyph(character);

			if (pair) {
				i++;

				if (monospace) advance = cellWidth * 2f;
			}

			if (glyphFace != face && count > 0) {
				Flush();
				x += runWidth;
				count = 0;
				runWidth = 0f;
			}

			face = glyphFace;
			_glyphIndices[count] = glyph;
			_glyphAdvances[count] = monospace && glyphFace == 0 && !pair ? cellWidth : advance;
			runWidth += _glyphAdvances[count];
			count++;
		}

		if (count > 0) Flush();

		void Flush() {
			SetColor(color);

			if (font.IsColorFace(face) && ColorFactory is { } factory) {
				DrawColorRun(factory, font, face, count, x, baselineY, color);
				return;
			}

			DrawRun(font, face, 0, count, x, baselineY);
		}
	}

	private void DrawRun(TextFont font, int face, int first, int count, float x, float baselineY) {
		_textRun.FontFace = font.FaceAt(face);
		_textRun.FontEmSize = font.SizeInPixels;
		_textRun.Indices = ExactIndices(first, count);
		_textRun.Advances = ExactAdvances(first, count);
		_context.DrawGlyphRun(new Vector2(x, baselineY), _textRun, _brush, Vortice.DCommon.MeasuringMode.Natural);
	}

	private DWrite.IDWriteFactory2? _colorFactory;
	private bool _colorFactoryResolved;

	private DWrite.IDWriteFactory2? ColorFactory {
		get {
			if (_colorFactoryResolved) return _colorFactory;

			_colorFactoryResolved = true;
			return _colorFactory = _dwrite.QueryInterfaceOrNull<DWrite.IDWriteFactory2>();
		}
	}

	private void DrawColorRun(DWrite.IDWriteFactory2 factory, TextFont font, int face, int count, float x, float baselineY, Color color) {
		for (int i = 0; i < count; i++) {
			ColorLayer[] layers = font.ColorLayers(factory, face, _glyphIndices[i]);

			foreach (ref readonly ColorLayer layer in layers.AsSpan()) {
				SetColor(layer.Over(color));
				_context.DrawGlyphRun(new Vector2(x, baselineY) + layer.Offset, layer.Run, _brush, Vortice.DCommon.MeasuringMode.Natural);
			}

			if (layers.Length == 0) {
				SetColor(color);
				DrawRun(font, face, i, 1, x, baselineY);
			}

			x += _glyphAdvances[i];
		}
	}

	public void EndFrame() {
	}

	public void FillTriangle(float x0, float y0, float x1, float y1, float x2, float y2, Color color) {
		SetColor(color);

		using D2D.ID2D1PathGeometry geometry = _factory.CreatePathGeometry();
		using (D2D.ID2D1GeometrySink sink = geometry.Open()) {
			sink.BeginFigure(new Vector2(x0, y0), D2D.FigureBegin.Filled);
			sink.AddLine(new Vector2(x1, y1));
			sink.AddLine(new Vector2(x2, y2));
			sink.EndFigure(D2D.FigureEnd.Closed);
			sink.Close();
		}

		_context.FillGeometry(geometry, _brush);
	}

	private D2D.ID2D1StrokeStyle? _roundStroke;

	public void FillPolygon(ReadOnlySpan<Vector2> points, Color color) {
		if (points.Length < 3) return;

		SetColor(color);

		using D2D.ID2D1PathGeometry geometry = Figure(points, D2D.FigureBegin.Filled, D2D.FigureEnd.Closed);
		_context.FillGeometry(geometry, _brush);
	}

	public void FillPolygon(ReadOnlySpan<Vector2> points, float top, float bottom, Color from, Color to) {
		if (points.Length < 3) return;

		using D2D.ID2D1GradientStopCollection stops = _context.CreateGradientStopCollection([new D2D.GradientStop(0f, new Vortice.Mathematics.Color4(from.R, from.G, from.B, from.A)), new D2D.GradientStop(1f, new Vortice.Mathematics.Color4(to.R, to.G, to.B, to.A))]);
		using D2D.ID2D1LinearGradientBrush brush = _context.CreateLinearGradientBrush(new D2D.LinearGradientBrushProperties(new Vector2(0f, top), new Vector2(0f, bottom)), stops);
		using D2D.ID2D1PathGeometry geometry = Figure(points, D2D.FigureBegin.Filled, D2D.FigureEnd.Closed);
		_context.FillGeometry(geometry, brush);
	}

	public void StrokePolyline(ReadOnlySpan<Vector2> points, float thickness, Color color) {
		if (points.Length < 2) return;

		SetColor(color);
		_roundStroke ??= _factory.CreateStrokeStyle(new D2D.StrokeStyleProperties { StartCap = D2D.CapStyle.Round, EndCap = D2D.CapStyle.Round, LineJoin = D2D.LineJoin.Round });

		using D2D.ID2D1PathGeometry geometry = Figure(points, D2D.FigureBegin.Hollow, D2D.FigureEnd.Open);
		_context.DrawGeometry(geometry, _brush, thickness, _roundStroke);
	}

	private D2D.ID2D1PathGeometry Figure(ReadOnlySpan<Vector2> points, D2D.FigureBegin begin, D2D.FigureEnd end) {
		D2D.ID2D1PathGeometry geometry = _factory.CreatePathGeometry();

		using D2D.ID2D1GeometrySink sink = geometry.Open();
		sink.BeginFigure(points[0], begin);

		for (int i = 1; i < points.Length; i++) sink.AddLine(points[i]);

		sink.EndFigure(end);
		sink.Close();

		return geometry;
	}

	public void DrawPixels(PixelBuffer pixels, float x, float y) => DrawPixels(pixels, x, y, pixels.Width, pixels.Height, 1f);

	public unsafe void DrawPixels(PixelBuffer pixels, float x, float y, float width, float height, float opacity) {
		if (pixels.Width <= 0 || pixels.Height <= 0) return;

		D2D.ID2D1Bitmap1? bitmap = pixels.NativeCache as D2D.ID2D1Bitmap1;

		if (bitmap is null || (int)bitmap.PixelSize.Width != pixels.Width || (int)bitmap.PixelSize.Height != pixels.Height) {
			bitmap?.Dispose();
			bitmap = _context.CreateBitmap(new Vortice.Mathematics.SizeI(pixels.Width, pixels.Height), 0, 0, new D2D.BitmapProperties1(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96f, 96f));
			pixels.NativeCache = bitmap;
			pixels.NativeVersion = -1;
		}

		if (pixels.NativeVersion != pixels.Version) {
			fixed (uint* source = pixels.Pixels) bitmap.CopyFromMemory((nint)source, (uint)(pixels.Width * 4));

			pixels.NativeVersion = pixels.Version;
		}

		_context.DrawBitmap(bitmap, new Vortice.Mathematics.Rect(x, y, width, height), opacity, D2D.BitmapInterpolationMode.NearestNeighbor, new Vortice.Mathematics.Rect(0f, 0f, pixels.Width, pixels.Height));
	}

	public unsafe byte[]? RasterizeGlyphs(string family, float size, ReadOnlySpan<char> characters, int cellWidth, int cellHeight) {
		int width = cellWidth * characters.Length;

		if (width <= 0 || cellHeight <= 0) return null;

		try {
			using Vortice.WIC.IWICImagingFactory wic = new();
			using Vortice.WIC.IWICBitmap bitmap = wic.CreateBitmap((uint)width, (uint)cellHeight, Vortice.WIC.PixelFormat.Format32bppPBGRA, Vortice.WIC.BitmapCreateCacheOption.CacheOnLoad);
			using D2D.ID2D1RenderTarget target = _factory.CreateWicBitmapRenderTarget(bitmap, new D2D.RenderTargetProperties(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied)));
			using DWrite.IDWriteTextFormat format = _dwrite.CreateTextFormat(family, DWrite.FontWeight.Bold, DWrite.FontStyle.Normal, DWrite.FontStretch.Normal, size);
			using D2D.ID2D1SolidColorBrush brush = target.CreateSolidColorBrush(new Vortice.Mathematics.Color4(1f, 1f, 1f, 1f));

			format.WordWrapping = DWrite.WordWrapping.NoWrap;
			target.TextAntialiasMode = D2D.TextAntialiasMode.Grayscale;

			using DWrite.IDWriteFontCollection collection = _dwrite.GetSystemFontCollection(false);
			float baseline = cellHeight / 2f;

			if (collection.FindFamilyName(family, out uint index)) {
				using DWrite.IDWriteFontFamily fontFamily = collection.GetFontFamily(index);
				using DWrite.IDWriteFont font = fontFamily.GetFirstMatchingFont(DWrite.FontWeight.Bold, DWrite.FontStretch.Normal, DWrite.FontStyle.Normal);
				DWrite.FontMetrics metrics = font.Metrics;
				float ascent = metrics.Ascent;
				float descent = metrics.Descent;
				baseline = (cellHeight / 2f) + (size * (ascent - descent) / (2f * (ascent + descent)));
			}

			target.BeginDraw();
			target.Clear(new Vortice.Mathematics.Color4(0f, 0f, 0f, 0f));

			for (int i = 0; i < characters.Length; i++) {
				using DWrite.IDWriteTextLayout layout = _dwrite.CreateTextLayout(characters[i].ToString(), format, 1000f, 1000f);
				float layoutBaseline = layout.LineMetrics is { Length: > 0 } lines ? lines[0].Baseline : size;
				target.DrawTextLayout(new System.Numerics.Vector2(i * cellWidth, baseline - layoutBaseline), layout, brush, D2D.DrawTextOptions.None);
			}

			target.EndDraw();

			byte[] coverage = new byte[width * cellHeight];
			using Vortice.WIC.IWICBitmapLock bits = bitmap.Lock(Vortice.WIC.BitmapLockFlags.Read);
			byte* data = (byte*)bits.Data.DataPointer;
			int stride = (int)bits.Stride;

			for (int y = 0; y < cellHeight; y++) {
				for (int x = 0; x < width; x++) coverage[(y * width) + x] = data[(y * stride) + (x * 4) + 3];
			}

			return coverage;
		}
		catch (SharpGen.Runtime.SharpGenException) {
			return null;
		}
	}

	public void DrawImage(Image image, float centreX, float centreY, float size) {
		float half = size / 2f;

		_context.DrawBitmap(
			image.Bitmap,
			new Vortice.Mathematics.Rect(centreX - half, centreY - half, size, size),
			1f,
			D2D.BitmapInterpolationMode.Linear,
			new Vortice.Mathematics.Rect(0f, 0f, image.Width, image.Height));
	}

	private int _clipDepth;
	private int _layerDepth;

	public void PushClip(float x, float y, float width, float height) {
		_context.PushAxisAlignedClip(
			new Vortice.Mathematics.Rect(x, y, width, height),
			D2D.AntialiasMode.Aliased);

		_clipDepth++;
	}

	public void ClearRectangle(float x, float y, float width, float height) {
		_context.PushAxisAlignedClip(new Vortice.Mathematics.Rect(x, y, width, height), D2D.AntialiasMode.Aliased);
		_context.Clear(new Vortice.Mathematics.Color4(0f, 0f, 0f, 0f));
		_context.PopAxisAlignedClip();
	}

	public void PopClip() {
		if (_clipDepth == 0) return;

		_context.PopAxisAlignedClip();
		_clipDepth--;
	}

	public void UnwindClips() {
		while (_layerDepth > 0) PopRoundedClip();

		while (_clipDepth > 0) PopClip();
	}

	public void PushRoundedClip(float x, float y, float width, float height, float radius) {
		using D2D.ID2D1RoundedRectangleGeometry geometry = _factory.CreateRoundedRectangleGeometry(
			new D2D.RoundedRectangle {
				Rect = new Vortice.Mathematics.Rect(x, y, width, height),
				RadiusX = radius,
				RadiusY = radius,
			});

		_context.PushLayer(
			new D2D.LayerParameters1 {
				ContentBounds = new Vortice.Mathematics.Rect(x, y, width, height),
				GeometricMask = geometry,
				MaskAntialiasMode = D2D.AntialiasMode.PerPrimitive,
				MaskTransform = Matrix3x2.Identity,
				Opacity = 1f,
			},
			null!);

		_layerDepth++;
	}

	public void PopRoundedClip() {
		if (_layerDepth == 0) return;

		_context.PopLayer();
		_layerDepth--;
	}

	private ushort[] ExactIndices(int first, int count) {
		ushort[] cached = count < _indexCache.Length ? _indexCache[count] ??= new ushort[count] : new ushort[count];
		_glyphIndices.AsSpan(first, count).CopyTo(cached);
		return cached;
	}

	private float[] ExactAdvances(int first, int count) {
		float[] cached = count < _advanceCache.Length ? _advanceCache[count] ??= new float[count] : new float[count];
		_glyphAdvances.AsSpan(first, count).CopyTo(cached);
		return cached;
	}

	private void EnsureGlyphCapacity(int required) {
		if (required <= _glyphIndices.Length) return;

		int capacity = _glyphIndices.Length;
		while (capacity < required) capacity *= 2;

		_glyphIndices = new ushort[capacity];
		_glyphAdvances = new float[capacity];
	}

	public void Dispose() {
		if (_disposed) return;

		_disposed = true;
		_textRun.FontFace = null;
		_iconRun.FontFace = null;
		_roundStroke?.Dispose();
		_brush.Dispose();
		_imageBrush?.Dispose();
		_colorFactory?.Dispose();
	}
}
