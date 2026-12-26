using D2D = Vortice.Direct2D1;
using DWrite = Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Direct3D11;
using Vortice.Direct3D;
using Vortice.DirectComposition;

using Tempo.Common.Render;

namespace Tempo.Render;

public sealed class RenderDevice : IRenderDevice, IDisposable
{
	private ID3D11Device _d3dDevice = null!;
	private ID3D11DeviceContext _d3dContext = null!;
	private static readonly D2D.BitmapProperties1 TargetProperties = new(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96f, 96f, D2D.BitmapOptions.Target | D2D.BitmapOptions.CannotDraw);

	private readonly nint _hwnd;
	private readonly D2D.ID2D1Factory1 _d2dFactory;
	private D2D.ID2D1Device _d2dDevice = null!;
	private D2D.ID2D1Bitmap1? _target;
	private IDCompositionSurface _surface = null!;
	private bool _drawn;
	private IDCompositionDevice _composition = null!;
	private IDCompositionTarget _compositionTarget = null!;
	private IDCompositionVisual _root = null!;
	private IDCompositionVisual _content = null!;
	private bool _lost;
	private bool _disposed;

	public RenderDevice(nint hwnd, int width, int height, float dpi) {
		_hwnd = hwnd;
		Dpi = dpi;
		Width = Math.Max(width, 1);
		Height = Math.Max(height, 1);
		_d2dFactory = D2D.D2D1.D2D1CreateFactory<D2D.ID2D1Factory1>(D2D.FactoryType.SingleThreaded);
		DWriteFactory = DWrite.DWrite.DWriteCreateFactory<DWrite.IDWriteFactory>();
		Open();
	}

	private void Open() {
		DeviceCreationFlags flags = DeviceCreationFlags.BgraSupport;

		FeatureLevel[] featureLevels =
		[
			FeatureLevel.Level_11_1,
			FeatureLevel.Level_11_0,
			FeatureLevel.Level_10_1,
			FeatureLevel.Level_10_0,
		];

		D3D11.D3D11CreateDevice(
			null,
			DriverType.Hardware,
			flags,
			featureLevels,
			out _d3dDevice,
			out _d3dContext).CheckError();

		using IDXGIDevice dxgiDevice = _d3dDevice.QueryInterface<IDXGIDevice>();
		using IDXGIAdapter adapter = dxgiDevice.GetAdapter();
		_composition = DComp.DCompositionCreateDevice<IDCompositionDevice>(dxgiDevice);
		_composition.CreateTargetForHwnd(_hwnd, true, out _compositionTarget).CheckError();
		_composition.CreateVisual(out _root).CheckError();
		_composition.CreateVisual(out _content).CheckError();

		CreateSurface();
		_root.AddVisual(_content, false, null).CheckError();
		_compositionTarget.SetRoot(_root).CheckError();
		_composition.Commit().CheckError();

		_d2dDevice = _d2dFactory.CreateDevice(dxgiDevice);
		Context = _d2dDevice.CreateDeviceContext(D2D.DeviceContextOptions.None);

		Context.Dpi = new Vortice.Mathematics.Size(96f, 96f);
	}

	private void Close() {
		Context?.Target = null;
		_target?.Dispose();
		_surface?.Dispose();
		_content?.Dispose();
		_root?.Dispose();
		_compositionTarget?.Dispose();
		_composition?.Dispose();
		Context?.Dispose();
		_d2dDevice?.Dispose();
		_d3dContext?.Dispose();
		_d3dDevice?.Dispose();

		_target = null;
		_surface = null!;
		_content = null!;
		_root = null!;
		_compositionTarget = null!;
		_composition = null!;
		Context = null!;
		_d2dDevice = null!;
		_d3dContext = null!;
		_d3dDevice = null!;
	}

	public bool Recover() {
		Close();

		try {
			Open();
			_lost = false;
			LastFailure = null;
			return true;
		}
		catch (SharpGen.Runtime.SharpGenException exception) {
			LastFailure = exception.Message.ReplaceLineEndings(string.Empty);
			Close();
			return false;
		}
	}

	public D2D.ID2D1DeviceContext Context { get; private set; } = null!;

	public D2D.ID2D1Factory1 Factory => _d2dFactory;

	internal ID3D11Device D3DDevice => _d3dDevice;

	internal ID3D11DeviceContext D3DContext => _d3dContext;

	public DWrite.IDWriteFactory DWriteFactory { get; private set; } = null!;

	public float Dpi { get; private set; }

	public int Width { get; private set; }

	public int Height { get; private set; }

	public string? LastFailure { get; private set; }

	public int GetWidth() => Width;

	public int GetHeight() => Height;

	public float GetDpi() => Dpi;

	public string? GetLastFailure() => LastFailure;

	public bool IsLost() => _lost;

	public void BeginDraw() {
		_drawn = false;

		if (!_lost) LastFailure = null;
	}

	public bool BeginPass(int left, int top, int right, int bottom) {
		if (_lost) return false;

		left = Math.Max(left, 0);
		top = Math.Max(top, 0);
		right = Math.Min(right, Width);
		bottom = Math.Min(bottom, Height);

		if (right <= left || bottom <= top) return false;

		try {
			using IDXGISurface surface = BeginSurface(new Vortice.RawRect(left, top, right, bottom), out Vortice.Mathematics.Int2 offset);
			_target = Context.CreateBitmapFromDxgiSurface(surface, TargetProperties);
			Context.Target = _target;
			Context.BeginDraw();
			Context.Transform = System.Numerics.Matrix3x2.CreateTranslation(offset.X - left, offset.Y - top);
			return true;
		}
		catch (SharpGen.Runtime.SharpGenException exception) {
			LastFailure = exception.Message.ReplaceLineEndings(string.Empty);
			return false;
		}
	}

	private const int BeginDrawSlot = 3;
	private static readonly Guid SurfaceId = typeof(IDXGISurface).GUID;

	private unsafe IDXGISurface BeginSurface(Vortice.RawRect area, out Vortice.Mathematics.Int2 offset) {
		Guid id = SurfaceId;
		Vortice.Mathematics.Int2 origin = default;
		nint surface = 0;
		void** methods = *(void***)_surface.NativePointer;
		SharpGen.Runtime.Result result = ((delegate* unmanaged<nint, Vortice.RawRect*, Guid*, nint*, Vortice.Mathematics.Int2*, int>)methods[BeginDrawSlot])(_surface.NativePointer, &area, &id, &surface, &origin);
		result.CheckError();
		offset = origin;
		return new IDXGISurface(surface);
	}

	public void EndPass() {
		SharpGen.Runtime.Result result = Context.EndDraw();

		if (result.Failure) LastFailure = $"0x{result.Code:X8} {result.Description}";

		if (result == D2D.ResultCode.RecreateTarget) _lost = true;

		Context.Transform = System.Numerics.Matrix3x2.Identity;
		Context.Target = null;
		_target?.Dispose();
		_target = null;
		_surface.EndDraw();
		_drawn = true;
	}

	private bool _commitPending;

	public void EndDraw() {
		if (_lost) return;

		if (_drawn || _commitPending) {
			_commitPending = false;
			_composition.Commit();
		}

		SharpGen.Runtime.Result reason = _d3dDevice.DeviceRemovedReason;

		if (reason.Success) return;

		_lost = true;
		LastFailure = $"0x{reason.Code:X8} {reason.Description}";
	}

	public void Clear(Theming.Color color) =>
		Context.Clear(new Vortice.Mathematics.Color4(color.R, color.G, color.B, color.A));

	public void Resize(int width, int height, float dpi) {
		width = Math.Max(width, 1);
		height = Math.Max(height, 1);

		if (width == Width && height == Height && Math.Abs(dpi - Dpi) < 0.01f) return;

		Dpi = dpi;
		Width = width;
		Height = height;

		if (_lost) return;

		try {
			CreateSurface();
			_commitPending = true;
		}
		catch (SharpGen.Runtime.SharpGenException exception) {
			LastFailure = exception.Message.ReplaceLineEndings(string.Empty);
			_lost = true;
		}
	}

	private void CreateSurface() {
		_surface?.Dispose();
		_composition.CreateSurface((uint)Width, (uint)Height, Format.B8G8R8A8_UNorm, Vortice.DXGI.AlphaMode.Premultiplied, out _surface).CheckError();
		_content.SetContent(_surface).CheckError();
	}

	public void Dispose() {
		if (_disposed) return;

		_disposed = true;
		Close();
		DWriteFactory.Dispose();
		_d2dFactory.Dispose();
	}
}
