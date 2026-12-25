using Tempo.Theming;

namespace Tempo.Common.Render;

public interface IRenderDevice
{
	int GetWidth();
	int GetHeight();
	float GetDpi();

	string? GetLastFailure();
	bool IsLost();

	void BeginDraw();
	bool BeginPass(int left, int top, int right, int bottom);
	void EndPass();
	void EndDraw();

	void Clear(Color color);
	void Resize(int width, int height, float dpi);
}
