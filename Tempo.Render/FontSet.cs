using DWrite = Vortice.DirectWrite;

using Tempo.Common.Render;

namespace Tempo.Render;

public sealed class FontSet : IFontSet, IDisposable
{
	private readonly DWrite.IDWriteFactory _factory;
	private string[] _uiFamily;
	private float _uiSize;
	private readonly float _labelSize;
	private readonly BundledFonts _bundled;

	private bool _disposed;

	public FontSet(DWrite.IDWriteFactory factory, string[] uiFamily, float uiSize, float labelSize, string iconFontPath, float scale) {
		_factory = factory;
		_uiFamily = uiFamily;
		_uiSize = uiSize;
		_labelSize = labelSize;

		Icons = new IconFont(factory, iconFontPath);
		_bundled = new BundledFonts(factory, Path.GetDirectoryName(iconFontPath) ?? AppContext.BaseDirectory);

		Scale = scale;
		Build(scale);
	}

	public TextFont Ui { get; private set; } = null!;

	public TextFont UiStrong { get; private set; } = null!;

	public TextFont UiSmall { get; private set; } = null!;

	public TextFont UiDescription { get; private set; } = null!;

	public IconFont Icons { get; }

	public float Scale { get; private set; }

	public ITextFont GetUi() => Ui;

	public ITextFont GetUiStrong() => UiStrong;

	public ITextFont GetUiSmall() => UiSmall;

	public ITextFont GetUiDescription() => UiDescription;

	public float GetScale() => Scale;

	private readonly Dictionary<(int Pixels, bool Strong), TextFont> _sized = [];

	public ITextFont GetUi(float size, bool strong = false) => Sized(size, strong);

	private readonly Dictionary<int, TextFont> _italic = [];

	public ITextFont GetUiItalic(float size) {
		int pixels = Math.Max(1, (int)MathF.Round(size * Scale));

		if (_italic.TryGetValue(pixels, out TextFont? font)) return font;

		font = new TextFont(_factory, _bundled.Collection, _uiFamily, pixels, TextWeight.Regular, 0f, italic: true);
		_italic[pixels] = font;
		return font;
	}

	private readonly Dictionary<(string[] Families, int Pixels), TextFont> _families = [];

	public ITextFont GetFamily(string[] families, float size) {
		int pixels = Math.Max(1, (int)MathF.Round(size * Scale));

		if (_families.TryGetValue((families, pixels), out TextFont? font)) return font;

		font = new TextFont(_factory, _bundled.Collection, families, pixels);
		_families[(families, pixels)] = font;
		return font;
	}

	private TextFont Sized(float size, bool strong) {
		int pixels = Math.Max(1, (int)MathF.Round(size * Scale));

		if (_sized.TryGetValue((pixels, strong), out TextFont? font)) return font;

		font = new TextFont(_factory, _bundled.Collection, _uiFamily, pixels, strong ? TextWeight.SemiBold : TextWeight.Regular);
		_sized[(pixels, strong)] = font;
		return font;
	}

	private void ClearSized() {
		foreach (TextFont font in _sized.Values) font.Dispose();

		foreach (TextFont font in _italic.Values) font.Dispose();

		_sized.Clear();
		_italic.Clear();
	}

	public bool Rescale(float scale) {
		if (MathF.Abs(scale - Scale) < 0.001f) return false;

		Rebuild(scale);
		return true;
	}

	public bool Configure(string[] uiFamily, float uiSize) {
		if (uiFamily.AsSpan().SequenceEqual(_uiFamily) && uiSize == _uiSize) return false;

		_uiFamily = uiFamily;
		_uiSize = uiSize;

		Rebuild(Scale);
		return true;
	}

	private void Rebuild(float scale) {
		TextFont oldUi = Ui;
		TextFont oldUiStrong = UiStrong;
		TextFont oldUiSmall = UiSmall;
		TextFont oldUiDescription = UiDescription;

		Build(scale);
		Scale = scale;
		ClearSized();

		oldUi.Dispose();
		oldUiStrong.Dispose();
		oldUiSmall.Dispose();
		oldUiDescription.Dispose();
	}

	private void Build(float scale) {
		DWrite.IDWriteFontCollection? bundled = _bundled.Collection;

		Ui = new TextFont(_factory, bundled, _uiFamily, MathF.Round(_uiSize * scale));
		UiStrong = new TextFont(_factory, bundled, _uiFamily, MathF.Round(_labelSize * scale), TextWeight.SemiBold);
		UiSmall = new TextFont(_factory, bundled, _uiFamily, MathF.Round(9f * scale), TextWeight.SemiBold);
		UiDescription = new TextFont(_factory, bundled, _uiFamily, MathF.Round(_uiSize * scale * 0.9f));
	}

	public void Dispose() {
		if (_disposed) return;

		_disposed = true;

		ClearSized();
		Ui?.Dispose();
		UiStrong?.Dispose();
		UiSmall?.Dispose();
		UiDescription?.Dispose();
		Icons?.Dispose();
		_bundled.Dispose();
	}
}
