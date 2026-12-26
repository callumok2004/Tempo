using System.Numerics;

using DWrite = Vortice.DirectWrite;

using Tempo.Theming;

namespace Tempo.Render;

internal readonly struct ColorLayer(DWrite.GlyphRun run, Vector2 offset, Color? color) : IDisposable
{
	private const ushort TextColorIndex = 0xFFFF;

	public DWrite.GlyphRun Run => run;

	public Vector2 Offset => offset;

	public Color Over(Color text) => color is { } own ? own.WithAlpha(own.A * text.A) : text;

	public static ColorLayer[] Translate(DWrite.IDWriteFactory2 factory, DWrite.GlyphRun glyph) {
		DWrite.IDWriteColorGlyphRunEnumerator? layers = null;

		try {
			if (factory.TranslateColorGlyphRun(Vector2.Zero, glyph, out layers).Failure || layers is null) return [];

			List<ColorLayer> result = [];

			while (layers.MoveNext()) {
				DWrite.ColorGlyphRun layer = layers.CurrentRun;
				Vortice.Mathematics.Color4 tint = layer.RunColor;
				layer.GlyphRun.FontFace?.AddRef();
				result.Add(new ColorLayer(layer.GlyphRun, new Vector2(layer.BaselineOriginX, layer.BaselineOriginY), layer.PaletteIndex == TextColorIndex ? null : new Color(tint.R, tint.G, tint.B, tint.A)));
			}

			return [.. result];
		}
		catch (SharpGen.Runtime.SharpGenException) {
			return [];
		}
		finally {
			layers?.Dispose();
		}
	}

	public void Dispose() => run.FontFace?.Dispose();
}
