namespace Tempo.Theming;

public static class Theme
{
	public static Color WindowBackground { get; private set; } = Color.Parse("#060606");
	public static Color CardBackground { get; private set; } = Color.Parse("#0606068c");
	public static Color CardBorder { get; private set; } = Color.Parse("#ffffff1a");
	public static Color CardBorderHover { get; private set; } = Color.Parse("#ffffff33");
	public static Color PlayerBackground { get; private set; } = Color.Parse("#06060680");
	public static Color SliderTrack { get; private set; } = Color.Parse("#ffffff33");
	public static Color SliderFill { get; private set; } = Color.Parse("#ffffff");

	public static Color Foreground { get; private set; } = Color.Parse("#ffffff");
	public static Color DescriptionForeground { get; private set; } = Color.Parse("#ffffffb3");
	public static Color DisabledForeground { get; private set; } = Color.Parse("#ffffff4d");
	public static Color FocusBorder { get; private set; } = Color.Parse("#d0bcff80");

	public static Color EditorBackground { get; private set; } = Color.Parse("#0f0d13");
	public static Color EditorForeground { get; private set; } = Color.Parse("#ffffff");
	public static Color SelectionBackground { get; private set; } = Color.Parse("#d0bcff40");

	public static Color CursorForeground { get; private set; } = Color.Parse("#d0bcff");

	public static Color ActivityBarActiveForeground { get; private set; } = Color.Parse("#d0bcff");
	public static Color ActivityBarActiveBackground { get; private set; } = Color.Parse("#ffffff1a");
	public static Color ActivityBarBadgeBackground { get; private set; } = Color.Parse("#d0bcff");
	public static Color ActivityBarBadgeForeground { get; private set; } = Color.Parse("#381e72");

	public static Color TitleBarForeground { get; private set; } = Color.Parse("#ffffffb3");

	public static Color ToolbarHoverBackground { get; private set; } = Color.Parse("#ffffff1a");

	public static Color MenuBackground { get; private set; } = Color.Parse("#1d1b20f2");
	public static Color MenuForeground { get; private set; } = Color.Parse("#ffffff");
	public static Color MenuBorder { get; private set; } = Color.Parse("#ffffff1a");
	public static Color MenuSelectionBackground { get; private set; } = Color.Parse("#ffffff1a");
	public static Color MenuSelectionForeground { get; private set; } = Color.Parse("#ffffff");
	public static Color MenuSeparatorBackground { get; private set; } = Color.Parse("#ffffff1a");

	public static Color SectionHeaderForeground { get; private set; } = Color.Parse("#ffffffb3");

	public static Color TabActiveForeground { get; private set; } = Color.Parse("#ffffff");

	public static Color ListHoverBackground { get; private set; } = Color.Parse("#ffffff12");
	public static Color ListActiveSelectionBackground { get; private set; } = Color.Parse("#ffffff1f");
	public static Color ListHighlightForeground { get; private set; } = Color.Parse("#d0bcff");
	public static Color WidgetBackground { get; private set; } = Color.Parse("#1d1b20f2");
	public static Color WidgetBorder { get; private set; } = Color.Parse("#ffffff1a");

	public static Color InputBackground { get; private set; } = Color.Parse("#ffffff12");
	public static Color DropdownBackground { get; private set; } = Color.Parse("#1d1b20");
	public static Color DropdownBorder { get; private set; } = Color.Parse("#ffffff1a");
	public static Color DropdownForeground { get; private set; } = Color.Parse("#ffffff");
	public static Color InputForeground { get; private set; } = Color.Parse("#ffffff");
	public static Color InputBorder { get; private set; } = Color.Parse("#ffffff1a");
	public static Color InputPlaceholderForeground { get; private set; } = Color.Parse("#ffffff80");

	public static Color ButtonBackground { get; private set; } = Color.Parse("#d0bcff");
	public static Color ButtonHoverBackground { get; private set; } = Color.Parse("#e0d2ff");
	public static Color ButtonForeground { get; private set; } = Color.Parse("#381e72");
	public static Color ButtonSecondaryBackground { get; private set; } = Color.Parse("#ffffff1a");
	public static Color ButtonSecondaryHoverBackground { get; private set; } = Color.Parse("#ffffff33");
	public static Color ButtonSecondaryForeground { get; private set; } = Color.Parse("#ffffff");

	public static Color BadgeBackground { get; private set; } = Color.Parse("#ffffff1a");
	public static Color BadgeForeground { get; private set; } = Color.Parse("#ffffffb3");

	public static Color HoverOverlay { get; private set; } = Color.Parse("#ffffff14");
	public static Color PressedOverlay { get; private set; } = Color.Parse("#00000033");

	public static Color Accent { get; private set; } = Color.Parse("#d0bcff");

	public static Color ErrorForeground { get; private set; } = Color.Parse("#f2b8b5");
	public static Color WarningForeground { get; private set; } = Color.Parse("#e3b341");
	public static Color InfoForeground { get; private set; } = Color.Parse("#d0bcff");

	public static Color ChartsRed { get; private set; } = Color.Parse("#f2b8b5");
	public static Color ChartsYellow { get; private set; } = Color.Parse("#e3b341");
	public static Color ChartsGreen { get; private set; } = Color.Parse("#1ed760");
	public static Color ChartsBlue { get; private set; } = Color.Parse("#9ecaff");

	public static Color InputOptionActiveBackground { get; private set; } = Color.Parse("#d0bcff33");
	public static Color InputOptionActiveBorder { get; private set; } = Color.Parse("#d0bcff");
	public static Color InputOptionActiveForeground { get; private set; } = Color.Parse("#ffffff");
	public static Color InputOptionHoverBackground { get; private set; } = Color.Parse("#ffffff1a");
	public static Color WidgetShadow { get; private set; } = Color.Parse("#00000099");
	public static Color EditorWidgetBackground { get; private set; } = Color.Parse("#1d1b20f2");
	public static Color EditorWidgetBorder { get; private set; } = Color.Parse("#ffffff1a");

	public static event Action? Changed;

	public static void ApplySeed(Color seed) {
		Palette.Oklch source = Palette.ToOklch(seed);
		float hue = source.H;
		float chroma = Math.Clamp(source.C, 0.02f, 0.12f);
		float neutral = MathF.Min(source.C * 0.35f, 0.025f);

		Color primary = Palette.FromOklch(0.82f, chroma, hue);
		Color primaryHover = Palette.FromOklch(0.88f, chroma * 0.85f, hue);
		Color onPrimary = Palette.FromOklch(0.26f, chroma * 0.7f, hue);

		Color onSecondaryContainer = Palette.FromOklch(0.9f, chroma * 0.35f, hue);
		SliderFill = onSecondaryContainer;
		SliderTrack = onSecondaryContainer.WithAlpha(0.2f);

		Accent = primary;
		ButtonBackground = primary;
		ButtonHoverBackground = primaryHover;
		ButtonForeground = onPrimary;
		CursorForeground = primary;
		ListHighlightForeground = primary;
		ActivityBarActiveForeground = primary;
		ActivityBarBadgeBackground = primary;
		ActivityBarBadgeForeground = onPrimary;
		InfoForeground = primary;
		InputOptionActiveBorder = primary;
		FocusBorder = primary.WithAlpha(0.5f);
		SelectionBackground = primary.WithAlpha(0.28f);
		InputOptionActiveBackground = primary.WithAlpha(0.2f);
		ListActiveSelectionBackground = primary.WithAlpha(0.18f);

		WindowBackground = Palette.FromOklch(0.12f, neutral, hue);
		CardBackground = Palette.FromOklch(0.12f, neutral, hue, 0.55f);
		PlayerBackground = Palette.FromOklch(0.1f, neutral, hue, 0.82f);

		Color surface = Palette.FromOklch(0.2f, neutral, hue, 0.96f);
		MenuBackground = surface;
		WidgetBackground = surface;
		EditorWidgetBackground = surface;
		DropdownBackground = surface.WithAlpha(1f);

		Changed?.Invoke();
	}
}
