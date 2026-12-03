using Tempo.Common.UI;

namespace Tempo.Shell.Controls;

public sealed class ControlPool<T>(Panel owner, Func<T> create) where T : Panel
{
	private readonly List<T> _items = [];
	private int _used;

	public int Count => _used;

	public T this[int index] => _items[index];

	public void Begin() => _used = 0;

	public T Take() {
		if (_used == _items.Count) {
			T created = create();
			_items.Add(created);
			owner.AddChild(created);
		}

		T item = _items[_used++];
		item.Visible = true;
		return item;
	}

	public void End() {
		for (int i = _used; i < _items.Count; i++) _items[i].Visible = false;
	}

	public void Hide() {
		_used = 0;
		End();
	}
}
