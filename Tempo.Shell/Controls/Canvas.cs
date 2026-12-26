using System.Runtime.InteropServices;

using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class Canvas(Panel owner)
{
	private enum OpKind : byte
	{
		Custom,
		Text,
		Icon,
		Image,
		Header,
		FillRectangle,
		FillRoundedRectangle,
		StrokeRoundedRectangle,
		FillCircle,
		PushClip,
		PopClip,
		PushRoundedClip,
		PopRoundedClip,
	}

	private struct Op
	{
		public OpKind Kind;
		public float X;
		public float Y;
		public float Width;
		public float Height;
		public float Radius;
		public float Thickness;
		public Color Color;
		public object? Target;
		public string? Name;
		public ReadOnlyMemory<char> Text;
	}

	private readonly List<Op> _ops = [];

	public void Clear() => _ops.Clear();

	public void Replay(IPainter painter) {
		float ox = owner.ScreenX;
		float oy = owner.ScreenY;

		foreach (ref readonly Op op in CollectionsMarshal.AsSpan(_ops)) {
			float x = ox + op.X;
			float y = oy + op.Y;

			switch (op.Kind) {
				case OpKind.Custom:
					((Action<IPainter, float, float>)op.Target!)(painter, ox, oy);
					break;
				case OpKind.Text:
					Draw.Text(painter, (ITextFont)op.Target!, op.Text.Span, x, y, op.Height, op.Color);
					break;
				case OpKind.Icon:
					Draw.Icon(painter, op.Name!, x, y, op.Width, op.Color);
					break;
				case OpKind.Image:
					Images.Draw(painter, op.Name, x, y, op.Width, op.Height, op.Radius, owner);
					break;
				case OpKind.Header:
					if (!((HeaderImage)op.Target!).Draw(painter, op.Name, x, y, op.Width, op.Height)) painter.FillRectangle(x, y, op.Width, op.Height, op.Color);
					break;
				case OpKind.FillRectangle:
					painter.FillRectangle(x, y, op.Width, op.Height, op.Color);
					break;
				case OpKind.FillRoundedRectangle:
					painter.FillRoundedRectangle(x, y, op.Width, op.Height, op.Radius, op.Color);
					break;
				case OpKind.StrokeRoundedRectangle:
					painter.StrokeRoundedRectangle(x, y, op.Width, op.Height, op.Radius, op.Thickness, op.Color);
					break;
				case OpKind.FillCircle:
					painter.FillCircle(x, y, op.Radius, op.Color);
					break;
				case OpKind.PushClip:
					painter.PushClip(x, y, op.Width, op.Height);
					break;
				case OpKind.PopClip:
					painter.PopClip();
					break;
				case OpKind.PushRoundedClip:
					painter.PushRoundedClip(x, y, op.Width, op.Height, op.Radius);
					break;
				case OpKind.PopRoundedClip:
					painter.PopRoundedClip();
					break;
			}
		}
	}

	public ITextFont GetUi(float size, bool strong = false) => Panel.Ui!.GetFonts().GetUi(size, strong);

	public void Custom(Action<IPainter, float, float> op) => _ops.Add(new Op { Kind = OpKind.Custom, Target = op });

	public void Text(ITextFont font, string? text, float x, float y, float height, Color color) => Text(font, text.AsMemory(), x, y, height, color);

	public void Text(ITextFont font, ReadOnlyMemory<char> text, float x, float y, float height, Color color) => _ops.Add(new Op { Kind = OpKind.Text, Target = font, Text = text, X = x, Y = y, Height = height, Color = color });

	public void Icon(string name, float centreX, float centreY, float size, Color color) => _ops.Add(new Op { Kind = OpKind.Icon, Name = name, X = centreX, Y = centreY, Width = size, Color = color });

	public void Image(string? url, float x, float y, float width, float height, float radius) => _ops.Add(new Op { Kind = OpKind.Image, Name = url, X = x, Y = y, Width = width, Height = height, Radius = radius });

	public void Header(HeaderImage header, string? url, float x, float y, float width, float height, Color fallback) => _ops.Add(new Op { Kind = OpKind.Header, Target = header, Name = url, X = x, Y = y, Width = width, Height = height, Color = fallback });

	public void FillRectangle(float x, float y, float width, float height, Color color) => _ops.Add(new Op { Kind = OpKind.FillRectangle, X = x, Y = y, Width = width, Height = height, Color = color });

	public void FillRoundedRectangle(float x, float y, float width, float height, float radius, Color color) => _ops.Add(new Op { Kind = OpKind.FillRoundedRectangle, X = x, Y = y, Width = width, Height = height, Radius = radius, Color = color });

	public void StrokeRoundedRectangle(float x, float y, float width, float height, float radius, float thickness, Color color) => _ops.Add(new Op { Kind = OpKind.StrokeRoundedRectangle, X = x, Y = y, Width = width, Height = height, Radius = radius, Thickness = thickness, Color = color });

	public void FillCircle(float centreX, float centreY, float radius, Color color) => _ops.Add(new Op { Kind = OpKind.FillCircle, X = centreX, Y = centreY, Radius = radius, Color = color });

	public void PushClip(float x, float y, float width, float height) => _ops.Add(new Op { Kind = OpKind.PushClip, X = x, Y = y, Width = width, Height = height });

	public void PopClip() => _ops.Add(new Op { Kind = OpKind.PopClip });

	public void PushRoundedClip(float x, float y, float width, float height, float radius) => _ops.Add(new Op { Kind = OpKind.PushRoundedClip, X = x, Y = y, Width = width, Height = height, Radius = radius });

	public void PopRoundedClip() => _ops.Add(new Op { Kind = OpKind.PopRoundedClip });
}
