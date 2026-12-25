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

	public static void Track(Panel owner, float x, float y, string uri, string[] artistNames, string[] artistUris, string? albumUri, Action? removeFromQueue = null) {
		CancellationTokenSource pending = Begin();
		Menu playlists = new();
		bool known = _playlists is not null;
		FillPlaylists(playlists, uri, _playlists);

		Shared.Clear();
		Shared.Add(new MenuItem("Add to playlist", submenu: playlists));
		MenuItem save = Shared.Add(SavedItem(uri, Saved.GetValueOrDefault(uri), "Remove from your Liked Songs", "Save to your Liked Songs"));
		Shared.Add(new MenuItem("Add to queue", action: () => Player.AddToQueue(uri)));

		if (removeFromQueue is not null) Shared.Add(new MenuItem("Remove from queue", action: removeFromQueue));

		Shared.AddSeparator();
		AddArtists(artistNames, artistUris);

		if (Navigator.CanOpen(albumUri)) Shared.Add(new MenuItem("Go to album", action: () => Navigator.Open?.Invoke(albumUri!)));

		Shared.AddSeparator();
		Shared.Add(new MenuItem("Share", submenu: ShareMenu(uri, "Copy Song Link")));
		Show(owner, x, y);

		_ = Task.Run(async () => {
			try {
				Task<bool[]> savedTask = Catalog.AreSavedAsync([uri], pending.Token);
				Task<LibraryOption[]> playlistsTask = Catalog.GetEditablePlaylistsAsync(uri, pending.Token);
				bool saved = (await savedTask) is [true];
				LibraryOption[] editable = await playlistsTask;

				Host.Post(() => {
					Saved[uri] = saved;
					_playlists = editable;

					if (pending.IsCancellationRequested) return;

					save.Update(saved ? "Remove from your Liked Songs" : "Save to your Liked Songs", SaveAction(uri, saved));

					if (!known || !playlists.IsOpen) FillPlaylists(playlists, uri, editable);
				});
			}
			catch (OperationCanceledException) {
			}
			catch (Exception exception) {
				Log.Write($"Context menu: {exception.Message}");

				Host.Post(() => {
					if (known || pending.IsCancellationRequested) return;

					playlists.Clear();
					playlists.Add(new MenuItem("Couldn't load playlists"));
				});
			}
		});
	}

	private static readonly Dictionary<string, bool> Saved = [];
	private static LibraryOption[]? _playlists;

	private static Action SaveAction(string uri, bool saved) => () => {
		Saved[uri] = !saved;
		Run(ToggleSavedAsync(uri, saved));
	};

	private static async Task ToggleSavedAsync(string uri, bool saved) {
		await (saved ? Catalog.RemoveAsync([uri], CancellationToken.None) : Catalog.SaveAsync([uri], CancellationToken.None));
		Host.Post(() => LibraryChanged?.Invoke());
	}

	private static MenuItem SavedItem(string uri, bool saved, string remove, string add) => new(saved ? remove : add, action: SaveAction(uri, saved));

	private static void FillPlaylists(Menu menu, string uri, LibraryOption[]? playlists) {
		menu.Clear();

		if (playlists is not { Length: > 0 }) {
			menu.Add(new MenuItem(playlists is null ? "Loading..." : "No playlists"));
			return;
		}

		foreach (LibraryOption playlist in playlists) {
			string target = playlist.Id;
			menu.Add(new MenuItem(playlist.Name, action: () => Run(Catalog.AddToPlaylistAsync(target, [uri], CancellationToken.None))));
		}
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

	public static Action? LibraryChanged { get; set; }

	private static async Task PinAsync(string uri, bool pinned) {
		await Catalog.PinAsync(uri, pinned, CancellationToken.None);
		Host.Post(() => LibraryChanged?.Invoke());
	}

	public static void Collection(Panel owner, float x, float y, string uri, bool artist, bool? pinned = null) {
		CancellationTokenSource pending = Begin();
		bool album = uri.Contains(":album:", StringComparison.Ordinal);
		string remove = artist ? "Unfollow" : album ? "Remove from Your Library" : "Remove from profile";
		string add = artist ? "Follow" : "Add to Your Library";
		MenuItem? save = null;

		Shared.Clear();

		if (artist || !uri.Contains(":collection", StringComparison.Ordinal)) save = Shared.Add(SavedItem(uri, Saved.GetValueOrDefault(uri), remove, add));

		if (pinned is { } isPinned) Shared.Add(new MenuItem(isPinned ? UnpinLabel(uri, artist, album) : PinLabel(uri, artist, album), action: () => Run(PinAsync(uri, !isPinned))));

		Shared.Add(new MenuItem("Add to queue", action: () => Player.AddToQueue(uri)));
		Shared.AddSeparator();
		Shared.Add(new MenuItem("Share", submenu: ShareMenu(uri, artist ? "Copy link to artist" : album ? "Copy Album Link" : "Copy link to playlist")));
		Show(owner, x, y);

		if (save is null) return;

		_ = Task.Run(async () => {
			try {
				bool saved = (await Catalog.AreSavedAsync([uri], pending.Token)) is [true];

				Host.Post(() => {
					Saved[uri] = saved;

					if (!pending.IsCancellationRequested) save.Update(saved ? remove : add, SaveAction(uri, saved));
				});
			}
			catch (OperationCanceledException) {
			}
			catch (Exception exception) {
				Log.Write($"Context menu: {exception.Message}");
			}
		});
	}

	public static void Devices(Panel owner, float x, float y) {
		CancellationTokenSource pending = Begin();

		_ = Task.Run(async () => {
			ConnectDevice[] devices = [];

			try {
				devices = await Connect.GetDevicesAsync(pending.Token);
			}
			catch (Exception exception) {
				if (pending.IsCancellationRequested) return;

				Log.Write($"Devices: {exception.Message}");
			}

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

	private static string Noun(string uri, bool artist, bool album) => artist ? "artist" : album ? "album" : uri.Contains(":folder:", StringComparison.Ordinal) ? "folder" : "playlist";

	private static string PinLabel(string uri, bool artist, bool album) => $"Pin {Noun(uri, artist, album)}";

	private static string UnpinLabel(string uri, bool artist, bool album) => $"Unpin {Noun(uri, artist, album)}";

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
