using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Core;
using Tempo.Theming;

namespace Tempo.Shell.Pages;

public sealed class MainView : ScrollPage
{
	private const int RetryMs = 10_000;

	private readonly PageKit _kit;

	private HomeSection[] _sections = [];
	private bool _loading;
	private string? _status;

	public MainView() => _kit = new PageKit(this, entity => Opened?.Invoke(entity)) { Zoom = 0.8f };

	public static string Describe(Entity entity) => entity.Description is { Length: > 0 } description ? description : entity.Kind == EntityKind.Artist ? "Artist" : entity.Subtitle;

	public Action<Entity>? Opened { get; set; }

	public static string Format(TimeSpan time) => new(Format(time, stackalloc char[16]));

	public static ReadOnlySpan<char> Format(TimeSpan time, Span<char> buffer) {
		int written;

		if (time.TotalHours >= 1) time.TryFormat(buffer, out written, @"h\:mm\:ss");
		else buffer.TryWrite($"{(int)time.TotalMinutes}:{time.Seconds:00}", out written);

		return buffer[..written];
	}

	public void Reload() {
		_stale = DateTime.UtcNow - _fetched >= TimeSpan.FromMinutes(5);
		Load();
	}

	private bool _stale;
	private DateTime _fetched;

	public void Load() {
		if (_loading || (_sections.Length > 0 && !_stale) || Session.GetState() != SessionState.Connected) return;

		_stale = false;
		_loading = true;

		if (_sections.Length == 0) _status = "Loading...";

		_ = Task.Run(async () => {
			try {
				HomeSection[] sections = await Catalog.GetHomeAsync(CancellationToken.None);

				Host.Post(() => {
					if (sections.Length > 0 || _sections.Length == 0) _sections = sections;

					_fetched = DateTime.UtcNow;
					_status = _sections.Length == 0 ? "Couldn't load Home." : null;
					_loading = false;
					Refresh();
				});
			}
			catch (Exception exception) {
				Log.Write($"Home failed: {exception.Message}");

				Host.Post(() => {
					if (_sections.Length == 0) _status = $"Couldn't load Home: {exception.Message}";

					_loading = false;
					Refresh();
				});

				await Task.Delay(RetryMs);
				Host.Post(Load);
			}
		});
	}

	protected override float Arrange(float top) {
		Canvas painter = Canvas;

		float scale = Scale;
		float y = top + (16f * scale);

		_kit.Begin();

		if (_status is not null) painter.Text(painter.GetUi(14f), _status, _kit.Left, y, 24f * scale, Theme.DescriptionForeground);

		for (int i = 0; i < _sections.Length; i++) {
			HomeSection section = _sections[i];

			if (section.Kind == HomeSectionKind.Spotlight) {
				HomeSection? beside = i + 1 < _sections.Length && _sections[i + 1].Kind == HomeSectionKind.Shelf ? _sections[++i] : null;
				y = Spotlight(painter, section, beside, y);
				continue;
			}

			y = section.Kind switch {
				HomeSectionKind.Shortcuts => _kit.Shortcuts(section.Items, y),
				HomeSectionKind.Baseline => _kit.Labelled(painter, section.Items, section.Labels, y, Describe, () => ShelfRequest.Of("Made for you", section.Items, Describe)),
				_ => Shelf(painter, section, y),
			};
		}

		_kit.End();
		return y + (48f * scale);
	}

	private float Shelf(Canvas painter, HomeSection section, float y, float? left = null, float? width = null) => _kit.Cards(painter, section.Title, null, section.Items, y, Describe, section.Total, section.Uri is { } uri ? () => new ShelfRequest(section.Title, cancellation => Catalog.GetHomeSectionAsync(uri, cancellation), Describe) : null, left, width);

	private float Spotlight(Canvas painter, HomeSection section, HomeSection? beside, float y) {
		float scale = Scale;
		float gap = 24f * scale;
		float half = beside is null ? _kit.Width : (_kit.Width - gap) / 2f;
		float top = _kit.Title(painter, section.Title.Length > 0 ? section.Title : "You might like", "Sponsored recommendation", y);
		float height = MathF.Min(half / 2f, 180f * scale * _kit.Zoom);
		_kit.Featured(section.Items[0], Describe(section.Items[0]), _kit.Left, top, half, height, spotlight: true);
		float bottom = top + height + (24f * scale);

		if (beside is null) return bottom;

		return MathF.Max(bottom, Shelf(painter, beside, y, _kit.Left + half + gap, half));
	}
}
