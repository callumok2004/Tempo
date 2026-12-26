using DWrite = Vortice.DirectWrite;

using Tempo.Common.Render;

namespace Tempo.Render;

public enum TextWeight
{
	Regular,
	SemiBold,
	Bold,
}

public sealed class TextFont : ITextFont, IDisposable
{
	private const int AsciiCount = 128;

	private readonly ushort[] _asciiGlyphs = new ushort[AsciiCount];
	private readonly float[] _asciiAdvances = new float[AsciiCount];
	private readonly Dictionary<char, (int Face, ushort Glyph, float Advance)> _extended = [];
	private readonly Dictionary<int, (int Face, ushort Glyph, float Advance)> _supplementary = [];
	private readonly List<(DWrite.IDWriteFontFace Face, float Scale, bool Color)> _fallbacks = [];
	private readonly Dictionary<string, int> _fallbackIndex = [];
	private readonly Dictionary<(int Face, ushort Glyph), ColorLayer[]> _colorLayers = [];
	private readonly DWrite.IDWriteFontFallback? _systemFallback;
	private readonly FallbackSource _source = new();
	private readonly DWrite.FontWeight _weight;
	private readonly DWrite.FontStyle _style;

	private readonly uint[] _codePointScratch = new uint[1];
	private readonly ushort[] _glyphScratch = new ushort[1];
	private readonly float _designScale;

	private DWrite.IDWriteFontCollection _collection;
	private DWrite.IDWriteFontFamily _family;
	private DWrite.IDWriteFont _font;
	private DWrite.IDWriteFontFace _fontFace;

	private bool _disposed;

	public TextFont(DWrite.IDWriteFactory factory, DWrite.IDWriteFontCollection? bundled, string[] familyCandidates, float sizeInPixels, TextWeight textWeight = TextWeight.Regular, float lineHeightOverride = 0f, bool italic = false) {
		DWrite.FontWeight weight = textWeight switch {
			TextWeight.SemiBold => DWrite.FontWeight.SemiBold,
			TextWeight.Bold => DWrite.FontWeight.Bold,
			_ => DWrite.FontWeight.Normal,
		};

		SizeInPixels = sizeInPixels;
		_weight = weight;
		_style = italic ? DWrite.FontStyle.Italic : DWrite.FontStyle.Normal;

		_collection = factory.GetSystemFontCollection(checkForUpdates: false);

		using (DWrite.IDWriteFactory2? factory2 = factory.QueryInterfaceOrNull<DWrite.IDWriteFactory2>()) _systemFallback = factory2?.SystemFontFallback;

		uint familyIndex = 0;
		FamilyName = familyCandidates.Length > 0 ? familyCandidates[0] : "Segoe UI";
		DWrite.IDWriteFontCollection source = _collection;

		foreach (string candidate in familyCandidates) {
			if (bundled is not null && bundled.FindFamilyName(candidate, out uint bundledIndex)) {
				source = bundled;
				familyIndex = bundledIndex;
				FamilyName = candidate;
				break;
			}

			if (_collection.FindFamilyName(candidate, out uint systemIndex)) {
				familyIndex = systemIndex;
				FamilyName = candidate;
				break;
			}
		}

		_family = source.GetFontFamily(familyIndex);
		_font = _family.GetFirstMatchingFont(weight, DWrite.FontStretch.Normal, italic ? DWrite.FontStyle.Italic : DWrite.FontStyle.Normal);
		_fontFace = _font.CreateFontFace();

		DWrite.FontMetrics metrics = _fontFace.Metrics;
		_designScale = sizeInPixels / metrics.DesignUnitsPerEm;

		Ascent = metrics.Ascent * _designScale;
		Descent = metrics.Descent * _designScale;

		LineHeight = lineHeightOverride > 0f
			? MathF.Round(lineHeightOverride)
			: MathF.Round((metrics.Ascent + metrics.Descent + metrics.LineGap) * _designScale);

		float leading = LineHeight - (Ascent + Descent);
		Baseline = MathF.Round(Ascent + (leading / 2f));

		ResolveAscii();

		CellWidth = _asciiAdvances['0'];
		_isMonospace = DetectMonospace();
	}

	public string FamilyName { get; }

	public float SizeInPixels { get; }

	public float CellWidth { get; }

	private readonly bool _isMonospace;

	public float LineHeight { get; }

	public float Baseline { get; }

	public string GetFamilyName() => FamilyName;

	public float GetSizeInPixels() => SizeInPixels;

	public float GetCellWidth() => CellWidth;

	public float GetLineHeight() => LineHeight;

	public float GetBaseline() => Baseline;

	public float GetAscent() => Ascent;

	public float GetDescent() => Descent;

	public bool IsMonospace() => _isMonospace;

	public float Ascent { get; }

	public float Descent { get; }

	internal DWrite.IDWriteFontFace FontFace => _fontFace;

	private void ResolveAscii() {
		uint[] codePoints = new uint[AsciiCount];
		for (int i = 0; i < AsciiCount; i++) codePoints[i] = (uint)i;

		ushort[] indices = new ushort[AsciiCount];
		_fontFace.GetGlyphIndices(codePoints, indices);

		DWrite.GlyphMetrics[] metrics = _fontFace.GetDesignGlyphMetrics(indices, isSideways: false);

		for (int i = 0; i < AsciiCount; i++) {
			_asciiGlyphs[i] = indices[i];
			_asciiAdvances[i] = metrics[i].AdvanceWidth * _designScale;
		}
	}

	private bool DetectMonospace() {
		float reference = _asciiAdvances['0'];
		for (char c = '!'; c <= '~'; c++) {
			if (MathF.Abs(_asciiAdvances[c] - reference) > 0.01f) return false;
		}

		return true;
	}

	public ushort GetGlyphIndex(char character) {
		if (character < AsciiCount) return _asciiGlyphs[character];

		return Resolve(character).Glyph;
	}

	public float GetAdvance(char character) {
		if (character < AsciiCount) return _asciiAdvances[character];

		return Resolve(character).Advance;
	}

	internal (int Face, ushort Glyph, float Advance) GetGlyph(char character) => character < AsciiCount ? (0, _asciiGlyphs[character], _asciiAdvances[character]) : Resolve(character);

	internal DWrite.IDWriteFontFace FaceAt(int face) => face == 0 ? _fontFace : _fallbacks[face - 1].Face;

	internal ColorLayer[] ColorLayers(DWrite.IDWriteFactory2 factory, int face, ushort glyph) {
		if (_colorLayers.TryGetValue((face, glyph), out ColorLayer[]? cached)) return cached;

		DWrite.GlyphRun run = new() { FontFace = FaceAt(face), FontEmSize = SizeInPixels, Indices = [glyph], Advances = [0f] };
		return _colorLayers[(face, glyph)] = ColorLayer.Translate(factory, run);
	}

	internal bool IsColorFace(int face) => face > 0 && _fallbacks[face - 1].Color;

	internal (int Face, ushort Glyph, float Advance) GetGlyph(int codePoint) {
		if (_supplementary.TryGetValue(codePoint, out (int Face, ushort Glyph, float Advance) cached)) return cached;

		(int Face, ushort Glyph, float Advance) resolved = (0, 0, CellWidth * 2f);

		if (Lookup(_fontFace, _designScale, (uint)codePoint) is { } primary) resolved = (0, primary.Glyph, primary.Advance);
		else if (Map(codePoint) is { } face && Lookup(_fallbacks[face].Face, _fallbacks[face].Scale, (uint)codePoint) is { } found) resolved = (face + 1, found.Glyph, found.Advance);

		_supplementary[codePoint] = resolved;
		return resolved;
	}

	private (int Face, ushort Glyph, float Advance) Resolve(char character) {
		if (_extended.TryGetValue(character, out (int Face, ushort Glyph, float Advance) cached)) return cached;

		(int Face, ushort Glyph, float Advance) resolved = (0, 0, CellWidth);

		if (Lookup(_fontFace, _designScale, character) is { } primary) resolved = (0, primary.Glyph, primary.Advance);
		else if (!char.IsSurrogate(character) && Map(character) is { } face && Lookup(_fallbacks[face].Face, _fallbacks[face].Scale, character) is { } found) resolved = (face + 1, found.Glyph, _isMonospace ? CellWidth * MathF.Max(1f, MathF.Round(found.Advance / CellWidth)) : found.Advance);

		_extended[character] = resolved;
		return resolved;
	}

	private int? Map(int codePoint) {
		if (_systemFallback is null) return null;

		uint length = _source.Set(codePoint);
		DWrite.IDWriteFont? mapped = null;

		try {
			_systemFallback.MapCharacters(_source, 0, length, _collection, FamilyName, _weight, _style, DWrite.FontStretch.Normal, 0, out mapped, out _);

			if (mapped is null) return null;

			using DWrite.IDWriteFontFamily family = mapped.FontFamily;
			using DWrite.IDWriteLocalizedStrings names = family.FamilyNames;
			string key = $"{names.GetString(0)}|{mapped.Weight}|{mapped.Style}";

			if (_fallbackIndex.TryGetValue(key, out int existing)) return existing;

			DWrite.IDWriteFontFace face = mapped.CreateFontFace();
			bool color;

			using (DWrite.IDWriteFontFace2? face2 = face.QueryInterfaceOrNull<DWrite.IDWriteFontFace2>()) color = face2 is not null && face2.IsColorFont;

			_fallbacks.Add((face, SizeInPixels / face.Metrics.DesignUnitsPerEm, color));
			_fallbackIndex[key] = _fallbacks.Count - 1;
			return _fallbacks.Count - 1;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or SharpGen.Runtime.SharpGenException) {
			return null;
		}
		finally {
			mapped?.Dispose();
		}
	}

	private (ushort Glyph, float Advance)? Lookup(DWrite.IDWriteFontFace face, float scale, char character) => Lookup(face, scale, (uint)character);

	private (ushort Glyph, float Advance)? Lookup(DWrite.IDWriteFontFace face, float scale, uint character) {
		try {
			_codePointScratch[0] = character;
			face.GetGlyphIndices(_codePointScratch, _glyphScratch);

			ushort glyph = _glyphScratch[0];

			if (glyph == 0) return null;

			DWrite.GlyphMetrics[] metrics = face.GetDesignGlyphMetrics([glyph], isSideways: false);
			return (glyph, metrics[0].AdvanceWidth * scale);
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or SharpGen.Runtime.SharpGenException) {
			return null;
		}
	}

	public float Measure(ReadOnlySpan<char> text) {
		if (_isMonospace) return text.Length * CellWidth;

		float width = 0f;

		for (int i = 0; i < text.Length; i++) {
			if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) {
				width += GetGlyph(char.ConvertToUtf32(text[i], text[i + 1])).Advance;
				i++;
				continue;
			}

			width += GetAdvance(text[i]);
		}

		return width;
	}

	public void Dispose() {
		if (_disposed) return;

		_disposed = true;

		foreach (ColorLayer[] layers in _colorLayers.Values)
			foreach (ColorLayer layer in layers) layer.Dispose();

		foreach ((DWrite.IDWriteFontFace Face, float Scale, bool Color) fallback in _fallbacks) fallback.Face.Dispose();

		_systemFallback?.Dispose();
		_source.Dispose();

		_fontFace?.Dispose();
		_font?.Dispose();
		_family?.Dispose();
		_collection?.Dispose();

		_fontFace = null!;
		_font = null!;
		_family = null!;
		_collection = null!;
	}
}
