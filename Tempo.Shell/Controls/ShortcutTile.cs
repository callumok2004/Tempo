using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class ShortcutTile : Panel
{
	public const float Height = 64f;
	private const float PlaySize = 32f;

	private readonly GlyphButton _play;
	private bool _pressed;

	public ShortcutTile() {
		Cursor = CursorCode.Hand;
		_play = new GlyphButton("play", 16f, () => {
			if (Entity is { } entity) Playback.Toggle(entity);
		}) {
			IconSource = () => Entity is { } entity && Playback.IsPlaying(entity.Uri) ? "pause" : "play",
			ShowWhen = () => Entity is { Kind: not (EntityKind.Profile or EntityKind.Genre or EntityKind.Query) } entity && (Hovered || Playback.IsCurrent(entity.Uri)),
		};
		_play.HoverChanged = Repaint;
		AddChild(_play);
	}

	public Entity? Entity { get; private set; }

	public Action<Entity>? Open { get; set; }

	private bool Hovered => IsCursorOver || _play.IsCursorOver;

	public void Bind(Entity entity) {
		Entity = entity;
		_play.MouseInputEnabled = entity.Kind is not (EntityKind.Profile or EntityKind.Genre or EntityKind.Query);
	}

	public override void PerformLayout() {
		float size = PlaySize * Scale;
		_play.SetBounds(Wide - size - (12f * Scale), (Tall - size) / 2f, size, size);
	}

	public override void OnCursorEntered() => Repaint();

	public override void OnCursorExited() {
		_pressed = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (Entity is not { } entity) return false;

		if (button == MouseButton.Right) {
			ContextMenus.Entity(this, x, y, entity);
			return true;
		}

		if (button != MouseButton.Left) return false;

		_pressed = true;
		Repaint();
		return true;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (!_pressed) return false;

		_pressed = false;
		Repaint();

		if (x >= 0f && y >= 0f && x < Wide && y < Tall && Entity is { } entity) Open?.Invoke(entity);

		return true;
	}

	public override void Paint(IPainter painter) {
		if (Entity is not { } entity) return;

		_play.Fill = Theme.ButtonBackground;
		_play.FillForeground = Theme.ButtonForeground;

		float scale = Scale;
		float radius = 4f * scale;
		Color background = Hovered ? Theme.ButtonSecondaryHoverBackground : Theme.ButtonSecondaryBackground;

		painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, radius, _pressed ? Theme.PressedOverlay.Over(background) : background);
		EntityRow.Art(painter, this, entity, ScreenX, ScreenY, Tall, false);

		float left = Tall + (12f * scale);
		float right = Hovered ? (PlaySize + 24f) * scale : 12f * scale;
		painter.PushClip(ScreenX + left, ScreenY, MathF.Max(0f, Wide - left - right), Tall);
		Draw.Text(painter, painter.GetUi(14f, strong: true), entity.Name, ScreenX + left, ScreenY, Tall, Playback.IsCurrent(entity.Uri) ? Theme.Accent : Theme.Foreground);
		painter.PopClip();
	}
}
