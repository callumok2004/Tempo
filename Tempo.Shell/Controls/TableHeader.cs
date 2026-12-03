using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class TableHeader : Panel
{
	private float _left;
	private float _right;

	public TableHeader() {
		AddChild(Number);
		AddChild(Title);
		AddChild(Album);
		AddChild(Added);
		AddChild(Duration);
	}

	public ColumnHeader Number { get; } = new("#", null, static () => { });

	public ColumnHeader Title { get; } = new("Title", null, static () => { });

	public ColumnHeader Album { get; } = new("Album", null, static () => { });

	public ColumnHeader Added { get; } = new("Date added", null, static () => { });

	public ColumnHeader Duration { get; } = new(string.Empty, "history", static () => { }) { AlignRight = true };

	public bool Sticky { get; set; }

	public void Layout(float left, float width, float album, float added) {
		float scale = Scale;
		float tall = Tall;
		float title = left + (40f * scale);
		float duration = left + width - (64f * scale);
		float titleEnd = album >= 0f ? album : added >= 0f ? added : duration;

		_left = left;
		_right = left + width;
		Number.SetBounds(left + (8f * scale), 0f, 32f * scale, tall);
		Title.SetBounds(title, 0f, MathF.Max(0f, titleEnd - title - (16f * scale)), tall);
		Album.Visible = album >= 0f;
		Album.SetBounds(MathF.Max(0f, album), 0f, MathF.Max(0f, (added >= 0f ? added : duration) - album - (16f * scale)), tall);
		Added.Visible = added >= 0f;
		Added.SetBounds(MathF.Max(0f, added), 0f, MathF.Max(0f, duration - added - (16f * scale)), tall);
		Duration.SetBounds(duration, 0f, 64f * scale, tall);
	}

	public override void Paint(IPainter painter) {
		if (Sticky) painter.FillRectangle(ScreenX, ScreenY, Wide, Tall, Theme.WindowBackground.WithAlpha(0.96f));

		painter.DrawHorizontalLine(ScreenY + Tall - Scale, ScreenX + _left, ScreenX + _right, Theme.CardBorder);
	}
}
