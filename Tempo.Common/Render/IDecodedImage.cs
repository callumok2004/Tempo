namespace Tempo.Common.Render;

public interface IDecodedImage : IDisposable
{
	int GetWidth();
	int GetHeight();
}
