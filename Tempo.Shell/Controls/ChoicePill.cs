using Tempo.UI.Controls;

namespace Tempo.Shell.Controls;

public sealed class ChoicePill : PillButton
{
	public ChoicePill() => Action = Choose;

	public int Index { get; set; }

	public Action<int>? Chosen { get; set; }

	private void Choose() => Chosen?.Invoke(Index);
}
