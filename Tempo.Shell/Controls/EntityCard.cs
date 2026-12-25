using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class EntityCard : Panel
{
	private const float Inset = 12f;
	private const float PlaySize = 48f;

	private readonly GlyphButton _play;
	private bool _pressed;

	public EntityCard() {
		Cursor = CursorCode.Hand;
		_play = new GlyphButton("play", 20f, () => {
			if (Entity is { } entity) Playback.Toggle(entity);
		}) {
			IconSource = () => Entity is { } entity && Playback.IsPlaying(entity.Uri) ? "pause" : "play",
			ShowWhen = () => Entity is { Kind: not (EntityKind.Profile or EntityKind.Genre or EntityKind.Query) } entity && (Hovered || Playback.IsCurrent(entity.Uri)),
		};
		_play.HoverChanged = Repaint;
		AddChild(_play);
	}

	public Entity? Entity { get; private set; }

	public string Subtitle { get; private set; } = string.Empty;

	public Action<Entity>? Open { get; set; }

	public bool Featured {
		get;
		set {
			if (field == value) return;

			field = value;
			InvalidateLayout();
		}
	}

	public float Zoom { get; set; } = 1f;

	public bool Spotlight {
		get;
		set {
			if (field == value) return;

			field = value;
			InvalidateLayout();
		}
	}

	public static float HeightFor(float width, float zoom = 1f) => width + (52f * Scale * zoom);

	public void Bind(Entity entity, string subtitle) {
		Entity = entity;
		Subtitle = subtitle;
		_play.MouseInputEnabled = entity.Kind is not (EntityKind.Profile or EntityKind.Genre or EntityKind.Query);
	}

	public override void PerformLayout() {
		float scale = Scale;
		float inset = Inset * scale;

		if (Spotlight) {
			float button = 36f * scale;
			_play.SetBounds(Tall + (16f * scale), Tall - button - (8f * scale), button, button);
			return;
		}

		if (Featured) {
			float featured = 52f * scale;
			_play.SetBounds(Wide - (72f * scale), Tall - (72f * scale), featured, featured);
			return;
		}

		inset *= Zoom;
		float image = Wide - (inset * 2f);
		float size = PlaySize * scale * Zoom;
		_play.SetBounds(Wide - inset - size - (8f * scale), inset + image - size - (8f * scale), size, size);
	}

	public override void OnCursorEntered() {
		Repaint();
	}

	private bool Hovered => IsCursorOver || _play.IsCursorOver;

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
		bool hover = Hovered;

		if (Spotlight) {
			PaintSpotlight(painter, entity, scale);
			return;
		}

		if (Featured) {
			PaintFeatured(painter, entity, scale, hover);
			return;
		}

		float zoom = Zoom;
		float inset = Inset * scale * zoom;
		float image = Wide - (inset * 2f);

		if (hover) painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, 12f * scale, _pressed ? Theme.PressedOverlay.Over(Theme.ListHoverBackground) : Theme.ListHoverBackground);

		EntityRow.Art(painter, this, entity, ScreenX + inset, ScreenY + inset, image, false);

		painter.PushClip(ScreenX + inset, ScreenY, image, Tall);
		Draw.Text(painter, painter.GetUi(15f * zoom), entity.Name, ScreenX + inset, ScreenY + inset + image + (8f * scale * zoom), 22f * scale * zoom, Playback.IsCurrent(entity.Uri) ? Theme.Accent : Theme.Foreground);
		Draw.Text(painter, painter.GetUi(13f * zoom), Subtitle, ScreenX + inset, ScreenY + inset + image + (30f * scale * zoom), 20f * scale * zoom, Theme.DescriptionForeground);
		painter.PopClip();
	}

	private void PaintSpotlight(IPainter painter, Entity entity, float scale) {
		float left = Tall + (16f * scale);
		EntityRow.Art(painter, this, entity, ScreenX, ScreenY, Tall, false);

		painter.PushClip(ScreenX + left, ScreenY, MathF.Max(0f, Wide - left), Tall);
		Draw.Text(painter, painter.GetUi(24f * Zoom, strong: true), entity.Name, ScreenX + left, ScreenY + (Tall / 2f) - (40f * scale * Zoom), 32f * scale * Zoom, Theme.Foreground);
		Draw.Text(painter, painter.GetUi(13f * Zoom), Subtitle, ScreenX + left, ScreenY + (Tall / 2f) - (6f * scale * Zoom), 20f * scale * Zoom, Theme.DescriptionForeground);
		painter.PopClip();
	}

	private void PaintFeatured(IPainter painter, Entity entity, float scale, bool hover) {
		float image = 92f * scale;
		float pad = 20f * scale;
		Color background = hover ? Theme.ButtonSecondaryHoverBackground : Theme.ButtonSecondaryBackground;

		painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, 8f * scale, _pressed ? Theme.PressedOverlay.Over(background) : background);
		EntityRow.Art(painter, this, entity, ScreenX + pad, ScreenY + pad, image, false);

		painter.PushClip(ScreenX + pad, ScreenY, Wide - (pad * 2f), Tall);
		Draw.Text(painter, painter.GetUi(30f, strong: true), entity.Name, ScreenX + pad, ScreenY + image + (28f * scale), 40f * scale, Theme.Foreground);
		Draw.Text(painter, painter.GetUi(13f), Subtitle, ScreenX + pad, ScreenY + image + (68f * scale), 20f * scale, Theme.DescriptionForeground);
		painter.PopClip();
	}
}
