using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed class EntityItem : Panel
{
	public const float Height = 56f;
	public const float QueryHeight = 44f;
	private const float ImageSize = 40f;

	private readonly Links _links;
	private bool _pressed;
	private bool _overImage;

	public EntityItem() {
		_links = new Links(this);
		Cursor = CursorCode.Hand;
	}

	public Entity? Entity { get; set; }

	public bool Selected { get; set; }

	public Action<Entity, bool>? Activate { get; set; }

	public Action? LinkFollowed { get; set; }

	public Action<Entity>? Remove { get; set; }

	private bool OverRemove(float x) => Remove is not null && x >= Wide - (40f * Scale);

	public static float HeightOf(Entity entity) => (entity.Kind == EntityKind.Query ? QueryHeight : Height) * Scale;

	private bool OverImage(float x) => Entity is { Kind: not EntityKind.Query } && x >= 8f * Scale && x <= (8f + ImageSize) * Scale;

	public override void OnCursorEntered() => Repaint();

	public override void OnCursorExited() {
		_links.Exit();
		_pressed = false;
		_overImage = false;
		Repaint();
	}

	public override void OnCursorMoved(float x, float y) {
		_links.Hover(x, y);
		bool image = OverImage(x);

		if (image == _overImage) return;

		_overImage = image;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (Entity is not { } entity) return false;

		if (button == MouseButton.Right) {
			ContextMenus.Entity(this, x, y, entity);
			return true;
		}

		if (button != MouseButton.Left) return false;

		if (_links.Press(x, y)) return true;

		if (OverRemove(x)) {
			Remove!(entity);
			return true;
		}

		_pressed = true;
		Repaint();
		return true;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return true;

		if (_links.Release(x, y)) {
			LinkFollowed?.Invoke();
			return true;
		}

		if (!_pressed) return true;

		_pressed = false;
		Repaint();

		if (x >= 0f && y >= 0f && x < Wide && y < Tall && Entity is { } entity) Activate?.Invoke(entity, OverImage(x));

		return true;
	}

	public override void Paint(IPainter painter) {
		if (Entity is not { } entity) return;

		float scale = Scale;
		_links.Clear();

		if (_pressed) painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, 4f * scale, Theme.PressedOverlay.Over(Theme.ListActiveSelectionBackground));
		else if (Selected) painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, 4f * scale, Theme.ListActiveSelectionBackground);
		else if (IsCursorOver) painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, 4f * scale, Theme.ListHoverBackground);

		float width = Remove is null ? Wide - (16f * scale) : Wide - (48f * scale);
		EntityRow.Paint(painter, this, entity, ScreenX + (8f * scale), ScreenY, width, Tall, ImageSize * scale, IsCursorOver && _overImage, IsCursorOver, _links);

		if (Remove is not null && (IsCursorOver || Selected)) Draw.Icon(painter, "dismiss", ScreenX + Wide - (20f * scale), ScreenY + (Tall / 2f), 14f * scale, Theme.DescriptionForeground);
	}
}
