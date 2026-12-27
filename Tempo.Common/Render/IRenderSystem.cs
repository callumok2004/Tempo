namespace Tempo.Common.Render;

public interface IRenderSystem
{
	void Init(nint window, int width, int height, float dpi, string[] uiFamily, float uiSize, float scale);
	void Shutdown();

	bool Recover();
	event Action? Restored;

	IRenderDevice GetDevice();
	IFontSet GetFonts();
	IPainter GetPainter();

	IVectorIcon? LoadIcon(string name);

	IDecodedImage? DecodeImage(string filePath, int maxSize);
	IImage? CreateImage(IDecodedImage decoded);
	IShaderImage? CreateShader(string name, int width, int height, int constants);
	void ReleaseImage(IImage image);

	IImage? CreateBackdrop(IImage cover, int width, int height, float blur, float brightness, float saturation);
	Theming.Color? ExtractSeedColor(string filePath);
}
