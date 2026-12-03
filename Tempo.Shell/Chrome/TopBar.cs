using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Chrome;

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
		Radius = Lucid.Radius,
		HoverRadius = Lucid.LargeRadius,
		FontSize = 14f,
		Placeholder = "What do you want to play?",
		TextInset = new Thickness(38f, 0f, 56f, 0f),
	};

	private static readonly Color CloseHover = Color.FromBytes(0xC4, 0x2B, 0x1C);

	private bool _maximized;

	public TopBar(Action openSettings, Action back, Action forward, Action home, Action processes) {
		Meter = new ResourceMeter(processes);
		_forward = new GlyphButton("chevron-right", 20f, forward);
		_settings = new GlyphButton("settings", 20f, () => {
			if ((Host.GetModifiers() & KeyModifiers.Shift) != 0) ContextMenus.Debug(_settings!, 0f, _settings!.Tall);
			else openSettings();
		});
		_back = new GlyphButton("chevron-left", 20f, back);
		_home = new GlyphButton("home-filled", 22f, home) { Fill = Theme.HoverOverlay, FillForeground = Theme.Foreground, FillRadius = Lucid.Radius, FillHoverRadius = Lucid.LargeRadius, Tip = "Home" };
		_back.Tip = "Go back";
		_forward.Tip = "Go forward";
		_settings.Tip = "Settings";
		Account = new AccountButton(openSettings);
		AddChild(Account);

		MouseInputEnabled = true;
		AddChild(_back);
		AddChild(_forward);
		AddChild(_home);
		AddChild(_search);
		AddChild(_settings);
		AddChild(Meter);

		_search.PaintAdornment = painter => {
			float scale = Scale;
			float centreY = _search.ScreenY + (_search.Tall / 2f);
			float right = _search.ScreenX + _search.Wide;
			Draw.Icon(painter, "search", _search.ScreenX + (24f * scale), centreY, 20f * scale, Theme.DescriptionForeground);
			painter.FillRectangle(right - (48f * scale), centreY - (12f * scale), scale, 24f * scale, Theme.CardBorderHover);
			Draw.Icon(painter, "library", right - (24f * scale), centreY, 20f * scale, Theme.DescriptionForeground);
		};
	}

	public ResourceMeter Meter { get; }

	public AccountButton Account { get; }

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

	private int _hovered = -1;

	private int ControlAt(float x, float y) => y >= 0f && y < Tall && x >= Wide - ControlsWidth ? Math.Min(2, (int)((x - (Wide - ControlsWidth)) / (Lucid.WindowButtonWidth * Scale))) : -1;

	private void SetHovered(int index) {
		if (index == _hovered) return;

		_hovered = index;
		Repaint();
	}

	public override void OnCursorMoved(float x, float y) => SetHovered(ControlAt(x, y));

	public override void OnCursorExited() => SetHovered(-1);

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
		float homeSize = searchHeight;

		_home.SetBounds(searchX - homeSize - (Lucid.Gap * scale), (Tall - homeSize) / 2f, homeSize, homeSize);
		_search.SetBounds(searchX, (Tall - searchHeight) / 2f, searchWidth, searchHeight);
		Account.SetBounds(Wide - ControlsWidth - button - (Lucid.Gap * scale), top, button, button);
		_settings.SetBounds(Account.X - button - (4f * scale), top, button, button);

		if (Ui?.GetFonts() is { } fonts) {
			float meterWidth = Meter.PreferredWidth(fonts);
			float meterHeight = 28f * scale;
			Meter.SetBounds(_settings.X - meterWidth - (Lucid.Gap * scale), (Tall - meterHeight) / 2f, meterWidth, meterHeight);
		}
	}

	public static string? StatusMessage() {
		if (Session.GetState() == SessionState.Failed) return Session.GetError() ?? "Sign-in failed";

		if (Player.GetSetupMessage() is { } setup) return setup;

		return Player.GetError();
	}

	public override void PostChildPaint(IPainter painter) {
		float scale = Scale;

		if (StatusMessage() is { } status) {
			float statusLeft = ScreenX + _forward.X + _forward.Wide + (16f * scale);
			float statusRight = ScreenX + _home.X - (16f * scale);

			if (statusRight > statusLeft) {
				bool error = Session.GetState() == SessionState.Failed || Player.GetSetupMessage() is null;
				painter.PushClip(statusLeft, ScreenY, statusRight - statusLeft, Tall);
				Draw.Text(painter, painter.GetUi(12f), status, statusLeft, ScreenY, Tall, error ? Theme.ErrorForeground : Theme.DescriptionForeground);
				painter.PopClip();
			}
		}

		float width = Lucid.WindowButtonWidth * scale;
		float left = ScreenX + Wide - ControlsWidth;
		float centreY = ScreenY + (32f * scale);

		ReadOnlySpan<string> icons = ["minimize", _maximized ? "restore" : "maximize", "dismiss"];

		for (int i = 0; i < icons.Length; i++) {
			bool hovered = i == _hovered;

			if (hovered) painter.FillRectangle(left + (width * i), ScreenY, width, Tall, i == 2 ? CloseHover : Theme.HoverOverlay);

			Draw.Icon(painter, icons[i], left + (width * i) + (width / 2f), centreY, 16f * scale, hovered ? Theme.Foreground : Theme.DescriptionForeground);
		}
	}
}
