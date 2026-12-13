using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Theming;

namespace Tempo.Shell.Pages;

public sealed class MainView : ScrollPage
{
	private readonly PageKit _kit;

	private HomeSection[] _sections = [];
	private bool _loading;
	private string? _status;

	public MainView() => _kit = new PageKit(this, entity => Opened?.Invoke(entity));

	public Action<Entity>? Opened { get; set; }

	public static string Format(TimeSpan time) => time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : $"{(int)time.TotalMinutes}:{time.Seconds:00}";

	public void Reload() {
		_stale = true;
		Load();
	}

	private bool _stale;

	public void Load() {
		if (_loading || (_sections.Length > 0 && !_stale) || Session.GetState() != SessionState.Connected) return;

		_stale = false;
		_loading = true;

		if (_sections.Length == 0) _status = "Loading...";

		_ = Task.Run(async () => {
			try {
				HomeSection[] sections = await Catalog.GetHomeAsync(CancellationToken.None);
				HomeSection[] kept = [.. sections
					.Where(section => section.Title.StartsWith("Recent", StringComparison.OrdinalIgnoreCase) || section.Title.StartsWith("Jump back in", StringComparison.OrdinalIgnoreCase) || (section.Title.StartsWith("Made For", StringComparison.OrdinalIgnoreCase) && !section.Title.Equals("Made for you", StringComparison.OrdinalIgnoreCase)))
					.GroupBy(section => section.Title, StringComparer.OrdinalIgnoreCase)
					.Select(group => new HomeSection(group.Key, [.. group.SelectMany(section => section.Items).DistinctBy(entity => entity.Uri)]))];

				Host.Post(() => {
					_sections = kept;
					_status = null;
					_loading = false;
					Refresh();
				});
			}
			catch (Exception exception) {
				Host.Post(() => {
					_status = $"Couldn't load Home: {exception.Message}";
					_loading = false;
					Refresh();
				});
			}
		});
	}

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		Load();

		float scale = Scale;
		float y = top + (16f * scale);

		_kit.Begin();

		if (_status is not null) painter.Text(painter.GetUi(14f), _status, _kit.Left, y, 24f * scale, Theme.DescriptionForeground);

		foreach (HomeSection section in _sections) y = _kit.Cards(painter, section.Title, null, section.Items, y);

		_kit.End();
		return y + (48f * scale);
	}
}
