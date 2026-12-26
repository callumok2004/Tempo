using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Pages;

public sealed class PageKit
{
	public const float Padding = 24f;
	public const float CardWidth = 180f;
	public const float CardGap = 8f;
	public const float SectionTitle = 48f;

	private readonly ScrollPage _owner;
	private readonly ControlPool<EntityCard> _cards;
	private readonly ControlPool<TrackRow> _rows;
	private readonly ControlPool<LinkButton> _links;
	private readonly ControlPool<PillButton> _pills;
	private readonly ControlPool<GlyphButton> _glyphs;
	private readonly ControlPool<ShortcutTile> _tiles;

	public PageKit(ScrollPage owner, Action<Entity> open) {
		_owner = owner;
		_cards = new ControlPool<EntityCard>(owner, () => new EntityCard { Open = open });
		_tiles = new ControlPool<ShortcutTile>(owner, () => new ShortcutTile { Open = open });
		_rows = new ControlPool<TrackRow>(owner, static () => new TrackRow());
		_links = new ControlPool<LinkButton>(owner, static () => new LinkButton { FontSize = 13f });
		_pills = new ControlPool<PillButton>(owner, static () => new PillButton());
		_glyphs = new ControlPool<GlyphButton>(owner, static () => new GlyphButton("play", 24f));
	}

	public float Zoom { get; set; } = 1f;

	private static float Scale => Panel.Scale;

	public void Begin() {
		_cards.Begin();
		_rows.Begin();
		_links.Begin();
		_pills.Begin();
		_glyphs.Begin();
		_tiles.Begin();
	}

	public void End() {
		_cards.End();
		_rows.End();
		_links.End();
		_pills.End();
		_glyphs.End();
		_tiles.End();
	}

	public float Left => Padding * Scale;

	public float Width => _owner.Wide - (Padding * 2f * Scale);

	public int PerRow(float width) {
		float gap = CardGap * Scale;
		return Math.Max(1, (int)((width + gap) / ((CardWidth * Scale * Zoom) + gap)));
	}

	public float Title(Canvas painter, string title, string? subtitle, float y, float size = 24f, float? left = null) {
		float scale = Scale * Zoom;
		float x = left ?? Left;
		size *= Zoom;
		painter.Text(painter.GetUi(size, strong: true), title, x, y, 36f * scale, Theme.Foreground);

		if (subtitle is null) return y + (SectionTitle * scale);

		painter.Text(painter.GetUi(13f * Zoom), subtitle, x, y + (34f * scale), 20f * scale, Theme.DescriptionForeground);
		return y + ((SectionTitle + 20f) * scale);
	}

	public float Link(string label, Action action, float x, float y, float height, bool alignRight = false, bool strong = true, bool bright = false) {
		LinkButton link = _links.Take();
		link.SetText(label);
		link.Action = action;
		link.Font = strong ? FontRole.UiStrong : FontRole.Ui;
		link.Foreground = bright ? Theme.Foreground : Theme.DescriptionForeground;
		float width = link.Measure();
		link.SetBounds(alignRight ? x - width : x, y, width, height);
		return width;
	}

	public float Pill(string label, Action action, float x, float y, float height, bool primary = false, bool outline = false) {
		PillButton pill = _pills.Take();
		pill.SetText(label);
		pill.Action = action;
		pill.Primary = primary;
		pill.Outline = outline;
		return pill.Place(x, y, height);
	}

	public float Pills(Entity[] items, float y, float height, Action<Entity> open) {
		float gap = CardGap * Scale;
		float x = Left;

		foreach (Entity entity in items) {
			PillButton pill = _pills.Take();
			pill.SetText(entity.Name);
			pill.Action = () => open(entity);
			pill.Primary = false;
			pill.Outline = false;
			float width = pill.Place(x, y, height);

			if (x > Left && x + width > Left + Width) {
				x = Left;
				y += height + gap;
				pill.Place(x, y, height);
			}

			x += width + gap;
		}

		return y + height;
	}

	public GlyphButton Glyph(string icon, Action action, float x, float y, float size, float iconSize = 28f) {
		GlyphButton glyph = _glyphs.Take();
		glyph.Icon = icon;
		glyph.IconSource = null;
		glyph.ActiveSource = null;
		glyph.IconSize = iconSize;
		glyph.Clicked = action;
		glyph.Fill = null;
		glyph.Active = false;
		glyph.Tip = null;
		glyph.Foreground = Theme.DescriptionForeground;
		glyph.SetBounds(x, y, size, size);
		return glyph;
	}

	public GlyphButton PlayButton(Func<string> icon, Action action, float x, float y, float size) {
		GlyphButton glyph = Glyph(icon(), action, x, y, size, 24f);
		glyph.IconSource = icon;
		glyph.Fill = Theme.ButtonBackground;
		glyph.FillForeground = Theme.ButtonForeground;
		return glyph;
	}

	public float Cards(Canvas painter, string title, string? subtitle, Entity[] items, float y, Func<Entity, string>? describe = null, int total = 0, Func<ShelfRequest>? showAll = null, float? left = null, float? width = null) {
		if (items.Length == 0) return y;

		float scale = Scale;
		float x = left ?? Left;
		float area = width ?? Width;
		int perRow = PerRow(area);
		float titleTop = y;

		y = Title(painter, title, subtitle, y, left: x);

		if (Math.Max(total, items.Length) > perRow) Link("Show all", () => _owner.ShowAll?.Invoke(showAll?.Invoke() ?? ShelfRequest.Of(title, items, describe)), x + area, titleTop, 36f * scale * Zoom, alignRight: true);

		return Grid(items, y, perRow, describe, x, area) + (24f * scale);
	}

	public float Shortcuts(Entity[] items, float y) {
		float scale = Scale;
		float gap = CardGap * scale;
		int columns = Width >= 900f * scale ? 4 : 2;
		int count = Math.Min(items.Length, columns * 2);
		float width = (Width - (gap * (columns - 1))) / columns;
		float height = ShortcutTile.Height * scale * Zoom;

		for (int i = 0; i < count; i++) {
			ShortcutTile tile = _tiles.Take();
			tile.Bind(items[i]);
			tile.SetBounds(Left + ((i % columns) * (width + gap)), y + ((i / columns) * (height + gap)), width, height);
		}

		int rows = count == 0 ? 0 : ((count - 1) / columns) + 1;
		return y + (rows * (height + gap)) + (24f * scale);
	}

	public float Labelled(Canvas painter, Entity[] items, string[] labels, float y, Func<Entity, string>? describe = null, Func<ShelfRequest>? showAll = null) {
		if (items.Length == 0) return y;

		float scale = Scale * Zoom;
		float gap = CardGap * Scale;
		float label = 32f * scale;
		int perRow = PerRow(Width);
		float cardWidth = (Width - (gap * (perRow - 1))) / perRow;
		int count = Math.Min(perRow, items.Length);

		if (items.Length > perRow && showAll is not null) {
			Link("Show all", () => _owner.ShowAll?.Invoke(showAll()), _owner.Wide - Left, y, label, alignRight: true);
			y += label;
		}

		for (int i = 0; i < count; i++) {
			float x = Left + (i * (cardWidth + gap));
			painter.PushClip(x, y, cardWidth, label);
			painter.Text(painter.GetUi(13f * Zoom, strong: true), i < labels.Length ? labels[i] : string.Empty, x + (12f * scale), y, label, Theme.Foreground);
			painter.PopClip();
		}

		return Grid(items, y + label, perRow, describe) + (24f * scale);
	}

	public float Grid(Entity[] items, float y, int limit, Func<Entity, string>? describe = null, float? left = null, float? width = null) {
		float scale = Scale;
		float gap = CardGap * scale;
		float area = width ?? Width;
		float x0 = left ?? Left;
		int perRow = PerRow(area);
		float cardWidth = (area - (gap * (perRow - 1))) / perRow;
		float height = EntityCard.HeightFor(cardWidth, Zoom);
		int count = Math.Min(limit, items.Length);
		int rows = count == 0 ? 0 : ((count - 1) / perRow) + 1;

		for (int i = 0; i < count; i++) {
			float cardY = y + ((i / perRow) * (height + gap));

			if (cardY > _owner.Tall || cardY + height < 0f) continue;

			Entity entity = items[i];
			EntityCard card = _cards.Take();
			card.Featured = false;
			card.Spotlight = false;
			card.Zoom = Zoom;
			card.Bind(entity, describe?.Invoke(entity) ?? (entity.Kind == EntityKind.Artist ? "Artist" : entity.Subtitle));
			card.SetBounds(x0 + ((i % perRow) * (cardWidth + gap)), cardY, cardWidth, height);
		}

		return y + (rows * (height + gap));
	}

	public EntityCard Featured(Entity entity, string subtitle, float x, float y, float width, float height, bool spotlight = false) {
		EntityCard card = _cards.Take();
		card.Featured = !spotlight;
		card.Spotlight = spotlight;
		card.Zoom = spotlight ? Zoom : 1f;
		card.Bind(entity, subtitle);
		card.SetBounds(x, y, width, height);
		return card;
	}

	public float Tracks(IReadOnlyList<TrackItem> items, float y, Action<int> play, int selected, Action<int> select, float albumAt = -1f, float extraAt = -1f, bool art = true, float? left = null, float? width = null, int first = 0, int count = int.MaxValue, bool numbers = true, bool durations = true, Action<int, TrackRow>? configure = null) {
		float scale = Scale;
		float row = TrackRow.Height * scale;
		float inset = 8f * scale;
		float x0 = (left ?? Left) - inset;
		float area = (width ?? Width) + (inset * 2f);

		int end = Math.Min(items.Count, count);

		for (int i = first + Math.Max(0, (int)(-y / row)); i < end; i++) {
			float rowY = y + ((i - first) * row);

			if (rowY > _owner.Tall) break;

			TrackRow track = _rows.Take();
			track.Bind(items[i], i);
			track.ShowArt = art;
			track.ShowNumber = numbers;
			track.ShowDuration = durations;
			track.Selected = i == selected;
			track.AlbumX = albumAt >= 0f ? inset + ((area - (inset * 2f)) * albumAt) : -1f;
			track.ExtraX = extraAt >= 0f ? inset + ((area - (inset * 2f)) * extraAt) : -1f;
			track.Play = play;
			track.Select = select;
			track.Uid = null;
			track.QueuedBy = null;
			track.Remove = null;
			track.DragMoved = null;
			track.Dropped = null;
			configure?.Invoke(i, track);
			track.SetBounds(x0, rowY, area, row);
		}

		return y + ((end - first) * row);
	}

	public static ITextFont TitleFont(Canvas painter, string title, float width, ReadOnlySpan<float> sizes) {
		foreach (float size in sizes) {
			ITextFont font = painter.GetUi(size, strong: true);

			if (font.Measure(title) <= width) return font;
		}

		return painter.GetUi(sizes[^1], strong: true);
	}

	public static TrackItem Item(Entity track, int number, string? extra = null) => new(track.Uri, track.Name, track.ImageUrl, track.ArtistNames, track.ArtistUris, track.Subtitle, track.AlbumName, track.AlbumUri, extra, track.Duration, true, false, number);
}
