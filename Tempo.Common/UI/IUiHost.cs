namespace Tempo.Common.UI;

public enum WindowHit : byte
{
	Client,
	Caption,
	Minimize,
	Maximize,
	Close,
}

public interface IWindowChrome
{
	WindowHit HitTest(float x, float y);
	void SetMaximized(bool maximized);
}

public enum UiDebug : byte
{
	PanelTree,
	Layout,
	Paint,
}

public interface IUiHost
{
	int Run(Panel root, IWindowChrome? chrome);

	void Minimize();
	void ToggleMaximize();
	void Close();

	void Post(Action work);
	void OnMediaKey(Action<uint> handler);

	KeyModifiers GetModifiers();
	bool IsDebugEnabled(UiDebug debug);
	void ToggleDebug(UiDebug debug);
}
