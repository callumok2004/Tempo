using System.Runtime.InteropServices;

using Tempo.Common.Render;

namespace Tempo.Render;

public sealed unsafe class DecodedImage(int width, int height, int sourceWidth, int sourceHeight) : IDecodedImage
{
	public nint Pixels { get; private set; } = (nint)NativeMemory.Alloc((nuint)width * (nuint)height * 4);

	public uint Stride => (uint)width * 4;

	public uint ByteCount => Stride * (uint)height;

	public int SourceWidth => sourceWidth;

	public int SourceHeight => sourceHeight;

	public int GetWidth() => width;

	public int GetHeight() => height;

	public void Dispose() {
		NativeMemory.Free((void*)Pixels);
		Pixels = 0;
	}
}
