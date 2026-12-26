using Tempo.Common.Spotify;
using Tempo.UI.Controls;

namespace Tempo.Shell.Controls;

public sealed class EntityPill : PillButton
{
	private readonly Action<Entity> _open;

	public EntityPill(Action<Entity> open) {
		_open = open;
		Action = Open;
	}

	public Entity? Entity { get; set; }

	private void Open() {
		if (Entity is { } entity) _open(entity);
	}
}
