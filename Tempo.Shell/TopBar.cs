using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell;

public sealed class TopBar : Panel
{
	private const float ButtonSize = 40f;
	private const float SearchWidth = 420f;
	private const float SearchHeight = 44f;

	private readonly GlyphButton _back;
	private readonly GlyphButton _forward;
	private readonly GlyphButton _home;
	private readonly GlyphButton _settings;
	private readonly TextEntry _search = new() {
		Pill = true,
		FontSize = 14f,
		Placeholder = "What do you want to play?",
		TextInset = new Thickness(38f, 0f, 0f, 0f),
	};

	private bool _maximized;

	public TopBar(Action openSettings, Action back, Action forward, Action home, Action processes) {
		Meter = new ResourceMeter(processes);
		_forward = new GlyphButton("chevron-right", 20f, forward);
		_settings = new GlyphButton("settings", 20f, openSettings);
		_back = new GlyphButton("chevron-left", 20f, back);
		_home = new GlyphButton("home-filled", 22f, home) { Fill = Theme.HoverOverlay, FillForeground = Theme.Foreground };

		MouseInputEnabled = true;
		AddChild(_back);
		AddChild(_forward);
		AddChild(_home);
		AddChild(_search);
		AddChild(_settings);
		AddChild(Meter);

		_search.PaintAdornment = painter => Draw.Icon(painter, "search", _search.ScreenX + (24f * Scale), _search.ScreenY + (_search.Tall / 2f), 20f * Scale, Theme.DescriptionForeground);
	}

	public ResourceMeter Meter { get; }

	public TextEntry Search => _search;

	public void SetHistory(bool back, bool forward) {
		_back.Foreground = back ? Theme.Foreground : Theme.DisabledForeground;
		_forward.Foreground = forward ? Theme.Foreground : Theme.DisabledForeground;
		_back.Repaint();
		_forward.Repaint();
	}

	public float ControlsWidth => 3f * Lucid.WindowButtonWidth * Scale;

	public bool Maximized {
		get => _maximized;
		set {
			if (_maximized == value) return;

			_maximized = value;
			Repaint();
		}
	}

	public WindowHit HitTest(float x, float y) {
		if (y < 0f || y >= Tall) return WindowHit.Client;

		float controlsLeft = Wide - ControlsWidth;

		if (x >= controlsLeft) {
			int index = (int)((x - controlsLeft) / (Lucid.WindowButtonWidth * Scale));
			return index switch {
				0 => WindowHit.Minimize,
				1 => WindowHit.Maximize,
				_ => WindowHit.Close,
			};
		}

		foreach (Panel child in Children) {
			if (child.Visible && x >= child.X && x < child.X + child.Wide && y >= child.Y && y < child.Y + child.Tall) return WindowHit.Client;
		}

		return WindowHit.Caption;
	}

	public override void PerformLayout() {
		float scale = Scale;
		float button = ButtonSize * scale;
		float top = (Tall - button) / 2f;
		float x = Lucid.Gap * 2f * scale;

		_back.SetBounds(x, top, button, button);
		x += button + (4f * scale);
		_forward.SetBounds(x, top, button, button);

		float searchWidth = MathF.Min(SearchWidth * scale, Wide - ControlsWidth - (2f * x) - (4f * button));
		float searchHeight = SearchHeight * scale;
		float searchX = (Wide - searchWidth) / 2f;
		float homeSize = searchHeight + (4f * scale);

		_home.SetBounds(searchX - homeSize - (Lucid.Gap * scale), (Tall - homeSize) / 2f, homeSize, homeSize);
		_search.SetBounds(searchX, (Tall - searchHeight) / 2f, searchWidth, searchHeight);
		_settings.SetBounds(Wide - ControlsWidth - button - (Lucid.Gap * scale), top, button, button);

		if (Ui?.GetFonts() is { } fonts) {
			float meterWidth = Meter.PreferredWidth(fonts);
			float meterHeight = 28f * scale;
			Meter.SetBounds(_settings.X - meterWidth - (Lucid.Gap * scale), (Tall - meterHeight) / 2f, meterWidth, meterHeight);
		}
	}

	public override void PostChildPaint(IPainter painter) {
		float scale = Scale;
		float width = Lucid.WindowButtonWidth * scale;
		float left = ScreenX + Wide - ControlsWidth;
		float centreY = ScreenY + (32f * scale);

		ReadOnlySpan<string> icons = ["minimize", _maximized ? "restore" : "maximize", "dismiss"];

		for (int i = 0; i < icons.Length; i++) Draw.Icon(painter, icons[i], left + (width * i) + (width / 2f), centreY, 16f * scale, Theme.DescriptionForeground);
	}
}
