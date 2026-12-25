using Tempo.Core;

namespace Tempo.Shell.Services;

public static class SavedItems
{
	public static void Set(string uri, bool saved, Action failed) => _ = Task.Run(async () => {
		try {
			await (saved ? Catalog.SaveAsync([uri], CancellationToken.None) : Catalog.RemoveAsync([uri], CancellationToken.None));
			Host.Post(static () => ContextMenus.LibraryChanged?.Invoke());
		}
		catch (Exception exception) {
			Log.Write($"Library save failed: {exception.Message}");
			Host.Post(failed);
		}
	});
}
