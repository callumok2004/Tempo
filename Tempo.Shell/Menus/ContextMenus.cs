using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Core;
using Tempo.Core.Native;
using Tempo.UI.Controls;

namespace Tempo.Shell.Menus;

public static class ContextMenus
{
	private static readonly Menu Shared = new();
	private static CancellationTokenSource? _pending;

	public static Action? OpenJam { get; set; }

	public static void Track(Panel owner, float x, float y, string uri, string[] artistNames, string[] artistUris, string? albumUri) {
		CancellationTokenSource pending = Begin();

		_ = Task.Run(async () => {
			bool saved = false;
			LibraryOption[] playlists = [];

			try {
				Task<bool[]> savedTask = Catalog.AreSavedAsync([uri], pending.Token);
				Task<LibraryOption[]> playlistsTask = Catalog.GetEditablePlaylistsAsync(uri, pending.Token);
				saved = (await savedTask) is [true];
				playlists = await playlistsTask;
			}
			catch (Exception exception) when (exception is not OperationCanceledException) {
				Log.Write($"Context menu: {exception.Message}");
			}
			catch (OperationCanceledException) {
				return;
			}

			Host.Post(() => {
				if (pending.IsCancellationRequested) return;

				Shared.Clear();
				Shared.Add(new MenuItem("Add to playlist", submenu: PlaylistMenu(uri, playlists)));
				Shared.Add(saved ? new MenuItem("Remove from your Liked Songs", action: () => Run(Catalog.RemoveAsync([uri], CancellationToken.None))) : new MenuItem("Save to your Liked Songs", action: () => Run(Catalog.SaveAsync([uri], CancellationToken.None))));
				Shared.Add(new MenuItem("Add to queue", action: () => Player.AddToQueue(uri)));
				Shared.AddSeparator();
				AddArtists(artistNames, artistUris);

				if (Navigator.CanOpen(albumUri)) Shared.Add(new MenuItem("Go to album", action: () => Navigator.Open?.Invoke(albumUri!)));

				Shared.AddSeparator();
				Shared.Add(new MenuItem("Share", submenu: ShareMenu(uri, "Copy Song Link")));
				Show(owner, x, y);
			});
		});
	}

	public static void Entity(Panel owner, float x, float y, Entity entity) {
		switch (entity.Kind) {
			case EntityKind.Track:
				Track(owner, x, y, entity.Uri, entity.ArtistNames, entity.ArtistUris, entity.AlbumUri);
				break;
			case EntityKind.Album:
			case EntityKind.Playlist:
			case EntityKind.Artist:
				Collection(owner, x, y, entity.Uri, entity.Kind == EntityKind.Artist);
				break;
		}
	}

	public static void TrackInfo(Panel owner, float x, float y, TrackInfo track) => Track(owner, x, y, track.Uri, track.Artists, track.ArtistUris, track.AlbumUri);

	public static void Collection(Panel owner, float x, float y, string uri, bool artist) {
		CancellationTokenSource pending = Begin();

		_ = Task.Run(async () => {
			bool saved = false;

			try {
				saved = (await Catalog.AreSavedAsync([uri], pending.Token)) is [true];
			}
			catch (Exception exception) when (exception is not OperationCanceledException) {
				Log.Write($"Context menu: {exception.Message}");
			}
			catch (OperationCanceledException) {
				return;
			}

			Host.Post(() => {
				if (pending.IsCancellationRequested) return;

				bool album = uri.Contains(":album:", StringComparison.Ordinal);
				Shared.Clear();

				if (artist) Shared.Add(saved ? new MenuItem("Unfollow", action: () => Run(Catalog.RemoveAsync([uri], CancellationToken.None))) : new MenuItem("Follow", action: () => Run(Catalog.SaveAsync([uri], CancellationToken.None))));
				else if (!uri.Contains(":collection", StringComparison.Ordinal)) Shared.Add(saved ? new MenuItem(album ? "Remove from Your Library" : "Remove from profile", action: () => Run(Catalog.RemoveAsync([uri], CancellationToken.None))) : new MenuItem("Add to Your Library", action: () => Run(Catalog.SaveAsync([uri], CancellationToken.None))));

				Shared.Add(new MenuItem("Add to queue", action: () => Player.AddToQueue(uri)));
				Shared.AddSeparator();
				Shared.Add(new MenuItem("Share", submenu: ShareMenu(uri, artist ? "Copy link to artist" : album ? "Copy Album Link" : "Copy link to playlist")));
				Show(owner, x, y);
			});
		});
	}

	public static void Devices(Panel owner, float x, float y) {
		CancellationTokenSource pending = Begin();

		_ = Task.Run(async () => {
			ConnectDevice[] devices = await Connect.GetDevicesAsync(pending.Token);

			Host.Post(() => {
				if (pending.IsCancellationRequested) return;

				Shared.Clear();

				JamSession? jam = Connect.Jam.Session;
				Shared.Add(new MenuItem(jam is null ? "Start a Jam" : jam.IsOwner ? "Your Jam" : "Jam", action: () => {
					if (Connect.Jam.Session is null) _ = Connect.StartJamAsync(CancellationToken.None);

					OpenJam?.Invoke();
				}));
				Shared.Add(new MenuItem(jam is null ? "Join a Jam" : "Jam settings", action: () => OpenJam?.Invoke()));

				if (devices.Length == 0) Shared.Add(new MenuItem("No other devices found"));

				foreach (ConnectDevice device in devices) {
					string id = device.Id;
					MenuItem item = new(device.Name, action: () => _ = Connect.TransferAsync(id, CancellationToken.None)) { Checked = device.Active };
					Shared.Add(item);
				}

				Show(owner, x, y);
			});
		});
	}

	public static void Debug(Panel owner, float x, float y) {
		Begin();
		Shared.Clear();

		foreach ((string label, UiDebug debug) in (ReadOnlySpan<(string, UiDebug)>)[("Panel tree", UiDebug.PanelTree), ("Visualise layout", UiDebug.Layout), ("Visualise paint", UiDebug.Paint)]) {
			UiDebug target = debug;
			Shared.Add(new MenuItem(label, action: () => Host.ToggleDebug(target)) { Checked = Host.IsDebugEnabled(debug) });
		}

		Show(owner, x, y);
	}

	private static CancellationTokenSource Begin() {
		CancellationTokenSource pending = new();
		Interlocked.Exchange(ref _pending, pending)?.Cancel();
		return pending;
	}

	private static void AddArtists(string[] names, string[] uris) {
		if (uris.Length == 1 && Navigator.CanOpen(uris[0])) {
			string only = uris[0];
			Shared.Add(new MenuItem("Go to artist", action: () => Navigator.Open?.Invoke(only)));
			return;
		}

		if (uris.Length <= 1) return;

		Menu artists = new();

		for (int i = 0; i < uris.Length; i++) {
			string artist = uris[i];

			if (Navigator.CanOpen(artist)) artists.Add(new MenuItem(i < names.Length ? names[i] : artist, action: () => Navigator.Open?.Invoke(artist)));
		}

		Shared.Add(new MenuItem("Go to artist", submenu: artists));
	}

	private static Menu PlaylistMenu(string uri, LibraryOption[] playlists) {
		Menu menu = new();

		if (playlists.Length == 0) {
			menu.Add(new MenuItem("No playlists"));
			return menu;
		}

		foreach (LibraryOption playlist in playlists) {
			string target = playlist.Id;
			menu.Add(new MenuItem(playlist.Name, action: () => Run(Catalog.AddToPlaylistAsync(target, [uri], CancellationToken.None))));
		}

		return menu;
	}

	private static void Run(Task task) => _ = task.ContinueWith(static failed => Log.Write($"Library action failed: {failed.Exception?.GetBaseException().Message}"), TaskContinuationOptions.OnlyOnFaulted);

	private static Menu ShareMenu(string uri, string label) {
		Menu share = new();
		share.Add(new MenuItem(label, action: () => Clipboard.SetText(WebLink(uri))));
		return share;
	}

	private static string WebLink(string uri) {
		string[] parts = uri.Split(':');
		return parts.Length >= 3 ? $"https://open.spotify.com/{parts[^2]}/{parts[^1]}" : uri;
	}

	private static void Show(Panel owner, float x, float y) {
		if (Panel.Ui is null) return;

		Shared.Open(owner.ScreenX + x, owner.ScreenY + y);
	}
}
