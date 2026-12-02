using Tempo.Common.Render;
using Tempo.Theming;

namespace Tempo.Shell;

public sealed class MainView : CardPanel
{
	public MainView() : base(string.Empty) { }

	public static string Format(TimeSpan time) => time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : $"{(int)time.TotalMinutes}:{time.Seconds:00}";

	public override void Paint(IPainter painter) {
		float scale = Scale;
		int hour = DateTime.Now.Hour;
		string greeting = hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
		Draw.Text(painter, painter.GetUi(28f, strong: true), greeting, ScreenX + (24f * scale), ScreenY + (16f * scale), 48f * scale, Theme.Foreground);
	}
}
