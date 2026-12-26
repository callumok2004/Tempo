using Tempo.Common.Spotify;
using Tempo.UI.Controls;

namespace Tempo.Shell.Controls;

public sealed class ShelfLink : LinkButton
{
	private readonly ScrollPage _owner;
	private string _title = string.Empty;
	private Entity[] _items = [];
	private Func<Entity, string>? _describe;
	private string? _uri;
	private Func<string, CancellationToken, Task<Entity[]>>? _load;

	public ShelfLink(ScrollPage owner) {
		_owner = owner;
		Action = Open;
	}

	public void Bind(string title, Entity[] items, Func<Entity, string>? describe, string? uri, Func<string, CancellationToken, Task<Entity[]>>? load) {
		_title = title;
		_items = items;
		_describe = describe;
		_uri = uri;
		_load = load;
	}

	private void Open() => _owner.ShowAll?.Invoke(_uri is { } uri && _load is { } load ? Remote(uri, load) : ShelfRequest.Of(_title, _items, _describe));

	private ShelfRequest Remote(string uri, Func<string, CancellationToken, Task<Entity[]>> load) => new(_title, cancellation => load(uri, cancellation), _describe);
}
