using Tempo.UI.Controls;

namespace Tempo.Shell.Controls;

public sealed class EntityLink : LinkButton
{
	public EntityLink() => Action = Open;

	public string? Uri { get; set; }

	private void Open() {
		if (Uri is { } uri) Navigator.Open?.Invoke(uri);
	}
}
