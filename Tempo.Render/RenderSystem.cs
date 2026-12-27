using Tempo.Common.Render;
using Tempo.Theming;

namespace Tempo.Render;

public sealed class RenderSystem : IRenderSystem
{
	private RenderDevice? _device;
	private FontSet? _fonts;
	private Painter? _painter;
	private readonly Dictionary<string, VectorIcon?> _icons = [];

	public void Init(nint window, int width, int height, float dpi, string[] uiFamily, float uiSize, float scale) {
		_device = new RenderDevice(window, width, height, dpi);
		_fonts = new FontSet(_device.DWriteFactory, uiFamily, uiSize, Metrics.FontSizeLabel, Path.Combine(AppContext.BaseDirectory, "Assets", "codicon.ttf"), scale);
		_painter = new Painter(_device, _fonts);
	}

	public event Action? Restored;

	public bool Recover() {
		if (_device is null || _painter is null || !_device.Recover()) return false;

		_painter.Attach(_device);
		Restored?.Invoke();
		return true;
	}

	public void Shutdown() {
		foreach (VectorIcon? icon in _icons.Values) icon?.Dispose();

		_icons.Clear();
		_painter?.Dispose();
		_fonts?.Dispose();
		_device?.Dispose();
		_painter = null;
		_fonts = null;
		_device = null;
	}

	public IRenderDevice GetDevice() => _device ?? throw new InvalidOperationException("Render system is not initialised.");

	public IFontSet GetFonts() => _fonts ?? throw new InvalidOperationException("Render system is not initialised.");

	public IPainter GetPainter() => _painter ?? throw new InvalidOperationException("Render system is not initialised.");

	public IDecodedImage? DecodeImage(string filePath, int maxSize) => Image.Decode(filePath, maxSize);

	public IImage? CreateImage(IDecodedImage decoded) => _device is null || _device.IsLost() ? null : Image.Create(_device, (DecodedImage)decoded);

	public IShaderImage? CreateShader(string name, int width, int height, int constants) => _device is null || _device.IsLost() ? null : ShaderImage.Create(_device, Path.Combine(AppContext.BaseDirectory, "Assets", "shaders", name), width, height, constants);

	public void ReleaseImage(IImage image) => (image as IDisposable)?.Dispose();

	public IImage? CreateBackdrop(IImage cover, int width, int height, float blur, float brightness, float saturation) => _device is null || _device.IsLost() ? null : Backdrop.Create(_device, (Image)cover, width, height, blur, brightness, saturation);

	public Color? ExtractSeedColor(string filePath) => Backdrop.ExtractSeed(filePath);

	public IVectorIcon? LoadIcon(string name) {
		if (_icons.TryGetValue(name, out VectorIcon? icon)) return icon;

		if (_device is null) return null;

		icon = VectorIcon.Load(_device.Factory, Path.Combine(AppContext.BaseDirectory, "Assets", "icons", name + ".svg"));
		_icons[name] = icon;
		return icon;
	}
}
