using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public class CardPanel(string title) : Panel
{
	protected const float HeaderHeight = 56f;

	public string Title { get; set; } = title;

	public override void PaintBackground(IPainter painter) => Draw.Card(painter, ScreenX, ScreenY, Wide, Tall, Scale);

	public override void Paint(IPainter painter) {
		if (Title.Length == 0) return;

		float scale = Scale;
		Draw.Text(painter, painter.GetUi(16f, strong: true), Title, ScreenX + (16f * scale), ScreenY, HeaderHeight * scale, Theme.Foreground);
	}
}
