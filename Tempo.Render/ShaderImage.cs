using System.Runtime.InteropServices;

using D2D = Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

using Tempo.Common.Render;

namespace Tempo.Render;

public sealed class ShaderImage : IShaderImage, IDisposable
{
	private readonly RenderDevice _device;
	private readonly ID3D11DeviceContext _context;
	private readonly int _width;
	private readonly int _height;
	private readonly ID3D11Texture2D _texture;
	private readonly ID3D11RenderTargetView _target;
	private readonly ID3D11VertexShader _vertex;
	private readonly ID3D11PixelShader _pixel;
	private readonly ID3D11Buffer _constants;
	private bool _disposed;

	private ShaderImage(RenderDevice device, byte[] vertex, byte[] pixel, int width, int height, int constants) {
		_device = device;
		_context = device.D3DContext;
		_width = width;
		_height = height;
		_texture = device.D3DDevice.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
		_target = device.D3DDevice.CreateRenderTargetView(_texture);
		_vertex = device.D3DDevice.CreateVertexShader(vertex);
		_pixel = device.D3DDevice.CreatePixelShader(pixel);
		_constants = device.D3DDevice.CreateBuffer(new BufferDescription((uint)(constants * sizeof(float)), BindFlags.ConstantBuffer));

		using IDXGISurface surface = _texture.QueryInterface<IDXGISurface>();
		Bitmap = device.Context.CreateBitmapFromDxgiSurface(surface, new D2D.BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96f, 96f));
	}

	internal D2D.ID2D1Bitmap1 Bitmap { get; }

	public static ShaderImage? Create(RenderDevice device, string path, int width, int height, int constants) {
		try {
			return new ShaderImage(device, File.ReadAllBytes(path + ".vs.cso"), File.ReadAllBytes(path + ".ps.cso"), width, height, constants);
		}
		catch (Exception exception) when (exception is SharpGen.Runtime.SharpGenException or IOException or UnauthorizedAccessException) {
			Core.Log.Write($"Shader: {exception.Message}");
			return null;
		}
	}

	public int GetWidth() => _width;

	public int GetHeight() => _height;

	public unsafe void Render(ReadOnlySpan<float> constants) {
		if (_disposed || _device.IsLost()) return;

		fixed (float* data = constants) _context.UpdateSubresource(_constants, 0, null, (nint)data, (uint)(constants.Length * sizeof(float)), 0);

		_context.IASetInputLayout(null);
		_context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
		_context.VSSetShader(_vertex);
		_context.PSSetShader(_pixel);
		_context.PSSetConstantBuffer(0, _constants);
		_context.RSSetViewport(0f, 0f, _width, _height);
		_context.OMSetRenderTargets(_target);
		_context.Draw(3, 0);
		_context.UnsetRenderTargets();
	}

	public void Dispose() {
		if (_disposed) return;

		_disposed = true;
		Bitmap.Dispose();
		_constants.Dispose();
		_pixel.Dispose();
		_vertex.Dispose();
		_target.Dispose();
		_texture.Dispose();
	}
}
