using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class HeaderImage
{
	private const float Blur = 16f;
	private const float Brightness = 0.8f;
	private const float Saturation = 1.5f;
	private const float Opacity = 0.8f;
	private const int SettleMs = 150;

	private readonly Panel _owner;
	private IImage? _backdrop;
	private string? _url;
	private int _width;
	private int _height;
	private int _nextWidth;
	private int _nextHeight;
	private bool _pending;
	private Debounce? _settled;

	public HeaderImage(Panel owner) {
		_owner = owner;
		Renders.Restored += Reset;
	}

	private void Reset() {
		if (_backdrop is not null) Renders.ReleaseImage(_backdrop);

		_backdrop = null;
		_url = null;
	}

	private void Settled() {
		if (_url is null || (_nextWidth == _width && _nextHeight == _height)) return;

		Build(_url, _nextWidth, _nextHeight);
		(_nextWidth, _nextHeight) = (_width, _height);
	}

	private void Request(string url, int width, int height) {
		_pending = true;
		Host.Post(() => Build(url, width, height));
	}

	private void Build(string url, int width, int height) {
		_pending = false;

		if (Images.Get(url, 640, _owner) is not { } cover) return;

		_url = url;
		(_width, _height) = (width, height);
		(_nextWidth, _nextHeight) = (width, height);

		IImage? backdrop = Renders.CreateBackdrop(cover, width, height, Blur, Brightness, Saturation);

		if (_backdrop is not null) Renders.ReleaseImage(_backdrop);

		_backdrop = backdrop;
		_owner.Repaint();
	}

	public bool Draw(IPainter painter, string? url, float x, float y, float width, float height) {
		if (url is null) return false;

		int w = Math.Max(1, (int)width);
		int h = Math.Max(1, (int)height);

		if (url != _url) {
			if (!_pending && Images.Get(url, 640, _owner) is not null) Request(url, w, h);
		}
		else if (w != _nextWidth || h != _nextHeight) {
			(_nextWidth, _nextHeight) = (w, h);
			(_settled ??= new Debounce(Settled, SettleMs)).Restart();
		}

		if (_backdrop is null || _url != url) return false;

		painter.PushClip(x, y, width, height);
		painter.DrawImage(_backdrop, x, y, width, height, false);
		painter.FillRectangle(x, y, width, height, Theme.WindowBackground.WithAlpha(1f - Opacity));
		painter.PopClip();
		return true;
	}
}
