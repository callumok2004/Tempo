using Tempo.Common.Render;
using Tempo.Common.UI;

namespace Tempo.UI.Controls;

public sealed class ImagePanel : Panel
{
	public IImage? Image {
		get;
		set {
			if (ReferenceEquals(field, value)) return;

			field = value;
			Repaint();
		}
	}

	public float ImageSize { get; set; } = 16f;

	public override void Paint(IPainter painter) {
		if (Image is { } image) painter.DrawImage(image, ScreenX + (Wide / 2f), ScreenY + (Tall / 2f), ImageSize * Scale);
	}
}
