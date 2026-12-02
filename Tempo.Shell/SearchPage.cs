using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell;

public sealed class SearchPage : CardPanel
{
	private const float Padding = 24f;
	private const float ChipHeight = 32f;
	private const float SectionTitle = 48f;
	private const float CardWidth = 180f;
	private const float CardGap = 12f;
	private const float SongRow = 56f;

	private enum Target : byte
	{
		Chip,
		Open,
		Play,
	}

	private readonly List<(Target Kind, int Index, Entity? Entity, float X, float Y, float W, float H)> _targets = [];
	private readonly Action<Entity> _open;

	private SearchResults? _results;
	private CancellationTokenSource? _search;
	private string? _status;
	private int _chip;
	private float _scroll;
	private float _contentHeight;
	private int _hovered = -1;

	public SearchPage(Action<Entity> open) : base(string.Empty) => _open = open;

	public string? Query { get; private set; }

	private static readonly (string Name, Func<SearchResults, Entity[]> Items)[] Chips = [
		("All", _ => []),
		("Songs", r => r.Tracks),
		("Artists", r => r.Artists),
		("Albums", r => r.Albums),
		("Playlists", r => r.Playlists),
		("Podcasts & Shows", r => r.Podcasts),
		("Episodes", r => r.Episodes),
		("Profiles", r => r.Profiles),
		("Genres & Moods", r => r.Genres),
	];

	public void Search(string query) {
		query = query.Trim();

		if (query == Query && _results is not null) return;

		Query = query;
		_results = null;
		_status = "Searching...";
		_chip = 0;
		_scroll = 0f;
		Repaint();

		CancellationTokenSource search = new();
		Interlocked.Exchange(ref _search, search)?.Cancel();

		_ = Task.Run(async () => {
			try {
				SearchResults results = await Catalog.SearchAsync(query, search.Token);

				Host.Post(() => {
					if (search.IsCancellationRequested) return;

					_results = results;
					_status = results.Top is null && results.Tracks.Length == 0 ? $"No results found for \"{query}\"" : null;
					Repaint();
				});
			}
			catch (OperationCanceledException) when (search.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => {
					_status = $"Search failed: {exception.Message}";
					Repaint();
				});
			}
		});
	}

	private int TargetAt(float x, float y) {
		for (int i = _targets.Count - 1; i >= 0; i--) {
			(_, _, _, float tx, float ty, float tw, float th) = _targets[i];

			if (x >= tx && x <= tx + tw && y >= ty && y <= ty + th) return i;
		}

		return -1;
	}

	public override void OnCursorMoved(float x, float y) {
		int target = TargetAt(x, y);
		Cursor = target >= 0 ? CursorCode.Hand : CursorCode.Arrow;

		if (target == _hovered) return;

		_hovered = target;
		Repaint();
	}

	public override void OnCursorExited() {
		_hovered = -1;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) => button == MouseButton.Left && TargetAt(x, y) >= 0;

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		int index = TargetAt(x, y);

		if (button != MouseButton.Left || index < 0) return false;

		(Target kind, int chip, Entity? entity, _, _, _, _) = _targets[index];

		switch (kind) {
			case Target.Chip:
				_chip = chip;
				_scroll = 0f;
				Repaint();
				break;
			case Target.Play when entity is not null:
				SearchHistory.Used(Query, entity);
				Playback.Toggle(entity);
				Repaint();
				break;
			case Target.Open when entity is not null:
				SearchHistory.Used(Query, entity);
				_open(entity);
				break;
		}

		return true;
	}

	public override bool OnMouseDoublePressed(MouseButton button, float x, float y) {
		int index = TargetAt(x, y);

		if (index >= 0 && _targets[index].Entity is { Kind: EntityKind.Track } track) {
			SearchHistory.Used(Query, track);
			Player.Play(track.Uri);
			return true;
		}

		return OnMousePressed(button, x, y);
	}

	public override bool OnMouseWheeled(int delta, float x, float y) {
		float next = Math.Clamp(_scroll - (delta / 120f * 120f * Scale), 0f, MathF.Max(0f, _contentHeight - Tall));

		if (next == _scroll) return true;

		_scroll = next;
		_hovered = -1;
		Repaint();
		return true;
	}

	public override void Paint(IPainter painter) {
		float scale = Scale;
		_targets.Clear();
		painter.PushClip(ScreenX, ScreenY, Wide, Tall);

		float y = (16f * scale) - _scroll;

		if (_results is { } results) {
			y = PaintChips(painter, results, y);

			if (_chip == 0) PaintAll(painter, results, y);
			else PaintSingle(painter, Chips[_chip].Items(results), y);
		}

		if (_status is not null) Draw.Text(painter, painter.GetUi(16f, strong: true), _status, ScreenX + (Padding * scale), ScreenY + y + (_results is null ? 0f : 64f * scale), 32f * scale, Theme.DescriptionForeground);

		painter.PopClip();
	}

	private float PaintChips(IPainter painter, SearchResults results, float y) {
		float scale = Scale;
		float x = Padding * scale;
		float height = ChipHeight * scale;
		ITextFont font = painter.GetUi(13f);

		for (int i = 0; i < Chips.Length; i++) {
			if (i > 0 && Chips[i].Items(results).Length == 0) continue;

			float width = font.Measure(Chips[i].Name) + (24f * scale);
			bool selected = i == _chip;
			bool hover = _targets.Count == _hovered;
			Color background = selected ? Theme.Foreground : hover ? Theme.ButtonSecondaryHoverBackground : Theme.ButtonSecondaryBackground;

			painter.FillRoundedRectangle(ScreenX + x, ScreenY + y, width, height, height / 2f, background);
			Draw.Text(painter, font, Chips[i].Name, ScreenX + x + (12f * scale), ScreenY + y, height, selected ? Theme.WindowBackground : Theme.Foreground);
			_targets.Add((Target.Chip, i, null, x, y, width, height));
			x += width + (8f * scale);
		}

		return y + height + (24f * scale);
	}

	private void PaintAll(IPainter painter, SearchResults results, float y) {
		float scale = Scale;
		float left = Padding * scale;
		float width = Wide - (Padding * 2f * scale);
		float topWidth = MathF.Min(width * 0.42f, 460f * scale);
		float songsX = left + topWidth + (24f * scale);
		float songsWidth = width - topWidth - (24f * scale);

		if (results.Top is { } top) {
			Section(painter, "Top result", left, y);
			PaintTopResult(painter, top, left, y + (SectionTitle * scale), topWidth, 220f * scale);
		}

		if (results.Tracks.Length > 0) {
			Section(painter, "Songs", songsX, y);
			float rowY = y + (SectionTitle * scale);

			for (int i = 0; i < Math.Min(4, results.Tracks.Length); i++) {
				PaintSong(painter, results.Tracks[i], songsX, rowY, songsWidth);
				rowY += SongRow * scale;
			}
		}

		y += (SectionTitle + 236f) * scale;

		foreach ((string title, Entity[] items) in (ReadOnlySpan<(string, Entity[])>)[("Artists", results.Artists), ("Albums", results.Albums), ("Playlists", results.Playlists), ("Podcasts", results.Podcasts), ("Episodes", results.Episodes), ("Profiles", results.Profiles)]) {
			if (items.Length == 0) continue;

			Section(painter, title, left, y);
			y = CardRow(painter, items, left, y + (SectionTitle * scale), width, wrap: false);
			y += 24f * scale;
		}

		_contentHeight = y + _scroll;
	}

	private void PaintSingle(IPainter painter, Entity[] items, float y) {
		float scale = Scale;
		float left = Padding * scale;
		float width = Wide - (Padding * 2f * scale);

		if (items.Length > 0 && items[0].Kind == EntityKind.Track) {
			foreach (Entity track in items) {
				PaintSong(painter, track, left, y, width);
				y += SongRow * scale;
			}
		}
		else y = CardRow(painter, items, left, y, width, wrap: true);

		_contentHeight = y + _scroll + (24f * scale);
	}

	private void Section(IPainter painter, string title, float x, float y) =>
		Draw.Text(painter, painter.GetUi(22f, strong: true), title, ScreenX + x, ScreenY + y, SectionTitle * Scale, Theme.Foreground);

	private void PaintTopResult(IPainter painter, Entity entity, float x, float y, float width, float height) {
		float scale = Scale;
		int index = _targets.Count;
		bool hover = _hovered == index || _hovered == index + 1;
		float image = 92f * scale;

		painter.FillRoundedRectangle(ScreenX + x, ScreenY + y, width, height, 8f * scale, hover ? Theme.ButtonSecondaryHoverBackground : Theme.ButtonSecondaryBackground);
		_targets.Add((Target.Open, 0, entity, x, y, width, height));

		EntityRow.Art(painter, this, entity, ScreenX + x + (20f * scale), ScreenY + y + (20f * scale), image, false);

		painter.PushClip(ScreenX + x + (20f * scale), ScreenY + y, width - (40f * scale), height);
		Draw.Text(painter, painter.GetUi(30f, strong: true), entity.Name, ScreenX + x + (20f * scale), ScreenY + y + image + (28f * scale), 40f * scale, Theme.Foreground);
		Draw.Text(painter, painter.GetUi(13f), EntityRow.Describe(entity), ScreenX + x + (20f * scale), ScreenY + y + image + (68f * scale), 20f * scale, Theme.DescriptionForeground);
		painter.PopClip();

		PlayButton(painter, entity, x + width - (72f * scale), y + height - (72f * scale), 52f * scale, hover);
	}

	private void PaintSong(IPainter painter, Entity track, float x, float y, float width) {
		float scale = Scale;
		float height = SongRow * scale;
		float image = 40f * scale;
		int index = _targets.Count;
		bool hoverRow = _hovered == index || _hovered == index + 1;
		bool hoverImage = _hovered == index + 1;

		if (hoverRow) painter.FillRoundedRectangle(ScreenX + x, ScreenY + y, width, height, 4f * scale, Theme.ListHoverBackground);

		_targets.Add((Target.Open, 0, track, x, y, width, height));
		_targets.Add((Target.Play, 0, track, x + (8f * scale), y + ((height - image) / 2f), image, image));

		EntityRow.Art(painter, this, track, ScreenX + x + (8f * scale), ScreenY + y + ((height - image) / 2f), image, hoverImage || (hoverRow && Playback.IsCurrent(track.Uri)));

		float textX = ScreenX + x + image + (20f * scale);
		string duration = MainView.Format(track.Duration);
		ITextFont body = painter.GetUi(13f);
		float durationX = ScreenX + x + width - body.Measure(duration) - (12f * scale);

		painter.PushClip(textX, ScreenY + y, MathF.Max(0f, durationX - textX - (12f * scale)), height);
		Draw.Text(painter, painter.GetUi(15f), track.Name, textX, ScreenY + y + (8f * scale), 22f * scale, Playback.IsCurrent(track.Uri) ? Theme.Accent : Theme.Foreground);
		Draw.Text(painter, body, track.Subtitle, textX, ScreenY + y + (29f * scale), 20f * scale, Theme.DescriptionForeground);
		painter.PopClip();

		Draw.Text(painter, body, duration, durationX, ScreenY + y, height, Theme.DescriptionForeground);
	}

	private float CardRow(IPainter painter, Entity[] items, float x, float y, float width, bool wrap) {
		float scale = Scale;
		float card = CardWidth * scale;
		float gap = CardGap * scale;
		int perRow = Math.Max(1, (int)((width + gap) / (card + gap)));
		card = (width - ((perRow - 1) * gap)) / perRow;
		float cardHeight = card + (64f * scale);
		int count = wrap ? items.Length : Math.Min(items.Length, perRow);

		for (int i = 0; i < count; i++) {
			int column = i % perRow;
			int row = i / perRow;
			PaintCard(painter, items[i], x + (column * (card + gap)), y + (row * (cardHeight + gap)), card, cardHeight);
		}

		int rows = count == 0 ? 0 : ((count - 1) / perRow) + 1;
		return y + (rows * (cardHeight + gap));
	}

	private void PaintCard(IPainter painter, Entity entity, float x, float y, float width, float height) {
		float scale = Scale;
		int index = _targets.Count;
		bool hover = _hovered == index || _hovered == index + 1;
		float inset = 12f * scale;
		float image = width - (inset * 2f);

		if (hover) painter.FillRoundedRectangle(ScreenX + x, ScreenY + y, width, height, 6f * scale, Theme.ListHoverBackground);

		_targets.Add((Target.Open, 0, entity, x, y, width, height));
		EntityRow.Art(painter, this, entity, ScreenX + x + inset, ScreenY + y + inset, image, false);

		painter.PushClip(ScreenX + x + inset, ScreenY + y, image, height);
		Draw.Text(painter, painter.GetUi(15f), entity.Name, ScreenX + x + inset, ScreenY + y + inset + image + (8f * scale), 22f * scale, Theme.Foreground);
		Draw.Text(painter, painter.GetUi(13f), entity.Kind == EntityKind.Artist ? "Artist" : entity.Subtitle, ScreenX + x + inset, ScreenY + y + inset + image + (30f * scale), 20f * scale, Theme.DescriptionForeground);
		painter.PopClip();

		PlayButton(painter, entity, x + width - inset - (56f * scale), y + inset + image - (56f * scale), 48f * scale, hover || Playback.IsCurrent(entity.Uri));
	}

	private void PlayButton(IPainter painter, Entity entity, float x, float y, float size, bool visible) {
		bool hover = _hovered == _targets.Count;
		_targets.Add((Target.Play, 0, entity, x, y, size, size));

		if (!visible) return;

		painter.FillCircle(ScreenX + x + (size / 2f), ScreenY + y + (size / 2f), size / 2f * (hover ? 1.05f : 1f), hover ? Theme.ButtonHoverBackground : Theme.ButtonBackground);
		Draw.Icon(painter, Playback.IsPlaying(entity.Uri) ? "pause" : "play", ScreenX + x + (size / 2f), ScreenY + y + (size / 2f), size * 0.4f, Theme.ButtonForeground);
	}
}
