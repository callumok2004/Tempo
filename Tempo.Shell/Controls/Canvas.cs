using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class Canvas(Panel owner)
{
	private readonly List<Action<IPainter, float, float>> _ops = [];

	public void Clear() => _ops.Clear();

	public void Replay(IPainter painter) {
		float x = owner.ScreenX;
		float y = owner.ScreenY;

		foreach (Action<IPainter, float, float> op in _ops) op(painter, x, y);
	}

	public ITextFont GetUi(float size, bool strong = false) => Panel.Ui!.GetFonts().GetUi(size, strong);

	public void Custom(Action<IPainter, float, float> op) => _ops.Add(op);

	public void Text(ITextFont font, string text, float x, float y, float height, Color color) => _ops.Add((painter, ox, oy) => Draw.Text(painter, font, text, ox + x, oy + y, height, color));

	public void Icon(string name, float centreX, float centreY, float size, Color color) => _ops.Add((painter, ox, oy) => Draw.Icon(painter, name, ox + centreX, oy + centreY, size, color));

	public void Image(string? url, float x, float y, float width, float height, float radius) => _ops.Add((painter, ox, oy) => Images.Draw(painter, url, ox + x, oy + y, width, height, radius, owner));

	public void FillRectangle(float x, float y, float width, float height, Color color) => _ops.Add((painter, ox, oy) => painter.FillRectangle(ox + x, oy + y, width, height, color));

	public void FillRoundedRectangle(float x, float y, float width, float height, float radius, Color color) => _ops.Add((painter, ox, oy) => painter.FillRoundedRectangle(ox + x, oy + y, width, height, radius, color));

	public void StrokeRoundedRectangle(float x, float y, float width, float height, float radius, float thickness, Color color) => _ops.Add((painter, ox, oy) => painter.StrokeRoundedRectangle(ox + x, oy + y, width, height, radius, thickness, color));

	public void FillCircle(float centreX, float centreY, float radius, Color color) => _ops.Add((painter, ox, oy) => painter.FillCircle(ox + centreX, oy + centreY, radius, color));

	public void PushClip(float x, float y, float width, float height) => _ops.Add((painter, ox, oy) => painter.PushClip(ox + x, oy + y, width, height));

	public void PopClip() => _ops.Add(static (painter, _, _) => painter.PopClip());

	public void PushRoundedClip(float x, float y, float width, float height, float radius) => _ops.Add((painter, ox, oy) => painter.PushRoundedClip(ox + x, oy + y, width, height, radius));

	public void PopRoundedClip() => _ops.Add(static (painter, _, _) => painter.PopRoundedClip());
}
