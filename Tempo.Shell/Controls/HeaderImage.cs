using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class HeaderImage(Panel owner)
{
	private const float Blur = 16f;
	private const float Brightness = 0.8f;
	private const float Saturation = 1.5f;
	private const float Opacity = 0.8f;

	private IImage? _backdrop;
	private string? _url;
	private int _width;
	private int _height;
	private bool _pending;

	private void Build(string url, int width, int height) {
		_pending = false;

		if (Images.Get(url, 640, owner) is not { } cover) return;

		IImage? backdrop = Renders.CreateBackdrop(cover, width, height, Blur, Brightness, Saturation);

		if (_backdrop is not null) Renders.ReleaseImage(_backdrop);

		_backdrop = backdrop;
		_url = url;
		_width = width;
		_height = height;
		owner.Repaint();
	}

	public bool Draw(IPainter painter, string? url, float x, float y, float width, float height) {
		if (url is null) return false;

		int w = Math.Max(1, (int)width);
		int h = Math.Max(1, (int)height);

		if ((url != _url || w != _width || h != _height || _backdrop is null) && !_pending && Images.Get(url, 640, owner) is not null) {
			_pending = true;
			Host.Post(() => Build(url, w, h));
		}

		if (_backdrop is null || _url != url) return false;

		painter.PushClip(x, y, width, height);
		painter.DrawImage(_backdrop, x, y, width, height, false);
		painter.FillRectangle(x, y, width, height, Theme.WindowBackground.WithAlpha(1f - Opacity));
		painter.PopClip();
		return true;
	}
}
