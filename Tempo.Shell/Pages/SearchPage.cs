using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Theming;

namespace Tempo.Shell.Pages;

public sealed class SearchPage : ScrollPage
{
	private const float ChipHeight = 32f;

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

	private readonly PageKit _kit;

	private SearchResults? _results;
	private TrackItem[] _songs = [];
	private CancellationTokenSource? _search;
	private string? _status;
	private int _chip;
	private int _selected = -1;

	public SearchPage(Action<Entity> open) => _kit = new PageKit(this, entity => {
		SearchHistory.Used(Query, entity);
		open(entity);
	});

	public string? Query { get; private set; }

	public void Search(string query) {
		query = query.Trim();

		if (query == Query && _results is not null) return;

		Query = query;
		_results = null;
		_songs = [];
		_status = "Searching...";
		_chip = 0;
		_selected = -1;
		ScrollToTop();

		CancellationTokenSource search = new();
		Interlocked.Exchange(ref _search, search)?.Cancel();

		_ = Task.Run(async () => {
			try {
				SearchResults results = await Catalog.SearchAsync(query, search.Token);
				TrackItem[] songs = [.. results.Tracks.Select((track, index) => PageKit.Item(track, index + 1))];

				Host.Post(() => {
					if (search.IsCancellationRequested) return;

					_results = results;
					_songs = songs;
					_status = results.Top is null && results.Tracks.Length == 0 ? $"No results found for \"{query}\"" : null;
					Refresh();
				});
			}
			catch (OperationCanceledException) when (search.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => {
					_status = $"Search failed: {exception.Message}";
					Refresh();
				});
			}
		});
	}

	private void PlaySong(int index) {
		if (_results is not { } results || index < 0 || index >= results.Tracks.Length) return;

		Entity track = results.Tracks[index];
		SearchHistory.Used(Query, track);
		_selected = index;

		if (Playback.IsCurrent(track.Uri)) Playback.Toggle(track);
		else Player.Play(track.Uri);

		Refresh();
	}

	private void SelectSong(int index) {
		_selected = index;
		Refresh();
	}

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		float scale = Scale;
		float y = top + (16f * scale);

		_kit.Begin();

		if (_results is { } results) {
			y = PaintChips(results, y);

			if (_chip == 0) y = PaintAll(painter, results, y);
			else y = PaintSingle(painter, Chips[_chip].Items(results), y);
		}

		if (_status is not null) painter.Text(painter.GetUi(16f, strong: true), _status, _kit.Left, y + (_results is null ? 0f : 64f * scale), 32f * scale, Theme.DescriptionForeground);

		_kit.End();
		return y + (24f * scale);
	}

	private float PaintChips(SearchResults results, float y) {
		float scale = Scale;
		float x = _kit.Left;
		float height = ChipHeight * scale;

		for (int i = 0; i < Chips.Length; i++) {
			if (i > 0 && Chips[i].Items(results).Length == 0) continue;

			int chip = i;
			x += _kit.Pill(Chips[i].Name, () => {
				_chip = chip;
				ScrollToTop();
			}, x, y, height, primary: i == _chip) + (8f * scale);
		}

		return y + height + (24f * scale);
	}

	private float PaintAll(Canvas painter, SearchResults results, float y) {
		float scale = Scale;
		float left = _kit.Left;
		float width = _kit.Width;
		float topWidth = MathF.Min(width * 0.42f, 460f * scale);
		float songsX = left + topWidth + (24f * scale);
		float songsWidth = width - topWidth - (24f * scale);

		if (results.Top is { } best) {
			Section(painter, "Top result", left, y);
			_kit.Featured(best, EntityRow.Describe(best), left, y + (PageKit.SectionTitle * scale), topWidth, 220f * scale);
		}

		if (_songs.Length > 0) {
			Section(painter, "Songs", songsX, y);
			_kit.Tracks(_songs[..Math.Min(4, _songs.Length)], y + (PageKit.SectionTitle * scale), PlaySong, index => index == _selected, SelectSong, left: songsX, width: songsWidth, numbers: false);
		}

		y += (PageKit.SectionTitle + 236f) * scale;

		foreach ((string title, Entity[] items) in (ReadOnlySpan<(string, Entity[])>)[("Artists", results.Artists), ("Albums", results.Albums), ("Playlists", results.Playlists), ("Podcasts", results.Podcasts), ("Episodes", results.Episodes), ("Profiles", results.Profiles)]) y = _kit.Cards(painter, title, null, items, y);

		return y;
	}

	private float PaintSingle(Canvas painter, Entity[] items, float y) {
		if (items.Length > 0 && items[0].Kind == EntityKind.Track) return _kit.Tracks(_songs, y, PlaySong, index => index == _selected, SelectSong, numbers: false);

		return _kit.Grid(items, y, items.Length);
	}

	private void Section(Canvas painter, string title, float x, float y) => painter.Text(painter.GetUi(22f, strong: true), title, x, y, PageKit.SectionTitle * Scale, Theme.Foreground);
}
