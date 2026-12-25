using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Shell.Services;
using Tempo.Theming;

namespace Tempo.Shell.Chrome;

public sealed class NowPlayingLook(Panel root)
{
	private const float Blur = 32f;
	private const float Brightness = 0.4f;
	private const float Saturation = 1.5f;
	private const int CoverDecodeSize = 640;
	private const int SettleMs = 150;

	private string? _coverUrl;
	private IImage? _cover;
	private IImage? _backdrop;
	private int _width;
	private int _height;
	private Debounce? _settled;

	public IImage? Backdrop => _backdrop;

	public void TrackChanged(string? coverUrl) {
		if (coverUrl == _coverUrl) return;

		_coverUrl = coverUrl;

		if (coverUrl is null) return;

		_ = LoadAsync(coverUrl);
	}

	public void Reset() {
		Replace(ref _cover, null);
		Replace(ref _backdrop, null);

		if (_coverUrl is { } url) _ = LoadAsync(url);
	}

	private async Task LoadAsync(string url) {
		byte[]? data = await Images.GetBytesAsync(url);

		if (data is null) return;

		(Color? seed, IDecodedImage? decoded) = await Task.Run(() => (Renders.ExtractSeedColor(data), Renders.DecodeImage(data, CoverDecodeSize)));

		Host.Post(() => {
			using IDecodedImage? pixels = decoded;

			if (url != _coverUrl) return;

			if (seed is { } color) {
				Theme.ApplySeed(color);
				HomeAssistant.TrackColor(color);
			}

			Replace(ref _cover, pixels is null ? null : Renders.CreateImage(pixels));
			Rebuild();
			root.Repaint();
		});
	}

	public void Resized(int width, int height) {
		if (width == _width && height == _height) return;

		_width = width;
		_height = height;

		if (_backdrop is null) Host.Post(Rebuild);
		else (_settled ??= new Debounce(Rebuild, SettleMs)).Restart();
	}

	private void Rebuild() {
		if (_cover is null || _width <= 0 || _height <= 0) return;

		Replace(ref _backdrop, Renders.CreateBackdrop(_cover, _width, _height, Blur, Brightness, Saturation));
		root.Repaint();
	}

	private static void Replace(ref IImage? slot, IImage? value) {
		if (slot is not null) Renders.ReleaseImage(slot);

		slot = value;
	}
}
