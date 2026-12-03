using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.UI.Controls;

public sealed class LinkButton : Button
{
	public LinkButton() {
		Font = FontRole.UiStrong;
		FontSize = 14f;
		Foreground = Theme.DescriptionForeground;
		HoverForeground = Theme.Foreground;
	}

	public LinkButton(ReadOnlySpan<char> text, Action action, float fontSize = 14f) : this() {
		SetText(text);
		Action = action;
		FontSize = fontSize;
	}

	public bool Underline { get; set; } = true;

	public float Measure() => Ui is { } ui ? MeasureContents(FontFor(ui.GetFonts()), Scale) + ((Padding.Left + Padding.Right) * Scale) : Wide;

	public float Place(float x, float y, float height) {
		float width = Measure();
		SetBounds(x, y, width, height);
		return width;
	}

	public override void PaintBackground(IPainter painter) {
	}

	public override void Paint(IPainter painter) {
		base.Paint(painter);

		if (!Underline || !IsCursorOver || !Enabled || Ui is not { } ui) return;

		ITextFont font = FontFor(ui.GetFonts());
		float baseline = ScreenY + ((Tall - font.GetLineHeight()) / 2f) + font.GetBaseline() + Scale;
		painter.FillRectangle(ScreenX + (Padding.Left * Scale), baseline, Wide - ((Padding.Left + Padding.Right) * Scale), Scale, HoverForeground ?? Foreground);
	}
}
