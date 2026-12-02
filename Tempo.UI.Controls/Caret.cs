namespace Tempo.UI.Controls;

public static class Caret
{
	public static bool Visible { get; set; } = true;

	public static void Reset() => Visible = true;
}
