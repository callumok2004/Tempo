using System.Diagnostics;

using Tempo.Common.Spotify;
using Tempo.Common.Voice;
using Tempo.Core;

namespace Tempo.Shell.Services;

public sealed record VoiceFeedback(string Icon, string Title, string Subtitle = "", string? ImageUrl = null);

public sealed class VoiceActions(Action<VoiceFeedback?> report)
{
	private const string LikedSongs = "spotify:collection:tracks";
	private const string Dj = "spotify:playlist:37i9dQZF1EYkqdzj48dyYq";
	private const int LibraryPageSize = 50;
	private const int LibraryPages = 4;
	private const int LikedPageSize = 100;
	private const float SameName = 0.72f;
	private const float CertainName = 0.86f;

	private const int FadeAbove = 10;
	private const int FadeMs = 500;
	private const int FadeStepMs = 16;

	private float _unmuted = 0.5f;
	private int _fade;

	public Action? OpenQueue { get; init; }

	public Action? OpenLyrics { get; init; }

	public Action? OpenHome { get; init; }

	public Action? OpenSettings { get; init; }

	public Action<string>? Search { get; init; }

	public Action<Entity>? Open { get; init; }

	private static TrackInfo? Track => Player.GetTrack();

	private static bool Playing => Player.GetState() is PlaybackState.Playing or PlaybackState.Loading;

	public void Run(VoiceCommand command) {
		switch (command.Action) {
			case VoiceAction.Cancel:
				report(null);
				break;
			case VoiceAction.Next:
				for (int i = Math.Max(1, command.Amount); i > 0; i--) Player.Next();

				Say("next", command.Amount > 1 ? $"Skipped {command.Amount} songs" : "Skipped");
				break;
			case VoiceAction.Previous:
				Player.Previous();
				Say("previous", "Previous song");
				break;
			case VoiceAction.Pause:
			case VoiceAction.Resume:
				bool pausing = Player.GetState() == PlaybackState.Playing;
				Player.TogglePause();

				if (pausing) Say("pause", "Paused");
				else Say("play", "Playing", Track?.Name ?? string.Empty);

				break;
			case VoiceAction.Restart:
				Player.Seek(TimeSpan.Zero);

				if (!Playing) Player.TogglePause();

				Say("previous", "From the top", Track?.Name ?? string.Empty);
				break;
			case VoiceAction.Seek:
				Seek(Player.GetPosition() + TimeSpan.FromSeconds(command.Amount), command.Amount < 0 ? "previous" : "next");
				break;
			case VoiceAction.SeekTo:
				Seek(TimeSpan.FromSeconds(command.Amount), "play");
				break;
			case VoiceAction.ChangeVolume:
				SetVolume(Player.GetVolume() + (command.Amount / 100f));
				break;
			case VoiceAction.SetVolume:
				SetVolume(command.Amount / 100f);
				break;
			case VoiceAction.Mute:
				if (Player.GetVolume() > 0f) _unmuted = Player.GetVolume();

				Fade(0f);
				Say("mute", "Muted");
				break;
			case VoiceAction.Unmute:
				if (Player.GetVolume() <= 0f) Fade(_unmuted);

				Say("volume", "Unmuted");
				break;
			case VoiceAction.Save:
				Save(true);
				break;
			case VoiceAction.Unsave:
				Save(false);
				break;
			case VoiceAction.Shuffle:
				Player.SetShuffle(true);
				Say("shuffle", "Shuffle on");
				break;
			case VoiceAction.Unshuffle:
				Player.SetShuffle(false);
				Say("shuffle", "Shuffle off");
				break;
			case VoiceAction.RepeatTrack:
				Player.SetRepeat(RepeatMode.Track);
				Say("repeat-one", "Repeating this song", Track?.Name ?? string.Empty);
				break;
			case VoiceAction.RepeatAll:
				Player.SetRepeat(RepeatMode.Context);
				Say("repeat", "Repeat on");
				break;
			case VoiceAction.RepeatOff:
				Player.SetRepeat(RepeatMode.Off);
				Say("repeat", "Repeat off");
				break;
			case VoiceAction.Identify:
				if (Track is { } track) Say("play", track.Name, string.Join(", ", track.Artists), track.CoverUrl);
				else Say("info", "Nothing is playing");

				break;
			case VoiceAction.Lyrics:
				OpenLyrics?.Invoke();
				Say("lyrics", "Lyrics");
				break;
			case VoiceAction.ShowQueue:
				OpenQueue?.Invoke();
				Say("queue", "Queue");
				break;
			case VoiceAction.ClearQueue:
				Player.ClearQueue();
				Say("queue", "Queue cleared");
				break;
			case VoiceAction.PlayLiked:
				_ = PlayLikedAsync(command.Shuffled);
				break;
			case VoiceAction.PlayDj:
				if (!Player.IsDj()) Player.Play(Dj);
				else if (!Playing) Player.TogglePause();

				Say("dj", "DJ");
				break;
			case VoiceAction.Play:
			case VoiceAction.Queue:
			case VoiceAction.Open:
				_ = FindAsync(command);
				break;
			case VoiceAction.AddToPlaylist:
				_ = AddToPlaylistAsync(command.Text);
				break;
			case VoiceAction.FollowArtist:
			case VoiceAction.UnfollowArtist:
				Follow(command.Action == VoiceAction.FollowArtist);
				break;
			case VoiceAction.Search:
				Search?.Invoke(command.Text);
				Say("search", command.Text);
				break;
			case VoiceAction.OpenLiked:
				Navigator.Open?.Invoke(LikedSongs);
				Say("heart-filled", "Liked Songs");
				break;
			case VoiceAction.OpenArtist:
				OpenCurrent(Track?.ArtistUris is [{ } artist, ..] ? artist : null, Track?.Artists is [{ } name, ..] ? name : string.Empty);
				break;
			case VoiceAction.OpenAlbum:
				OpenCurrent(Track?.AlbumUri, Track?.Album ?? string.Empty);
				break;
			case VoiceAction.Home:
				OpenHome?.Invoke();
				Say("home-filled", "Home");
				break;
			case VoiceAction.Settings:
				OpenSettings?.Invoke();
				Say("settings", "Settings");
				break;
			default:
				Say("info", "Didn't catch that");
				break;
		}
	}

	private void Say(string icon, string title, string subtitle = "", string? imageUrl = null) => report(new VoiceFeedback(icon, title, subtitle, imageUrl));

	private void Seek(TimeSpan position, string icon) {
		if (Track is not { } track) {
			Say("info", "Nothing is playing");
			return;
		}

		TimeSpan target = TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, track.Duration.Ticks));
		Player.Seek(target);
		Say(icon, $"{(int)target.TotalMinutes}:{target.Seconds:00}", track.Name);
	}

	private void SetVolume(float volume) {
		volume = Math.Clamp(volume, 0f, 1f);
		Fade(volume);
		Say(volume > 0f ? "volume" : "mute", $"{Percent(volume)}%");
	}

	private static int Percent(float volume) => (int)MathF.Round(volume * 100f);

	private void Fade(float target) {
		int fade = ++_fade;
		float from = Player.GetVolume();

		if (Math.Abs(Percent(target) - Percent(from)) <= FadeAbove) Player.SetVolume(target);
		else _ = FadeAsync(fade, from, target);
	}

	private async Task FadeAsync(int fade, float from, float target) {
		long started = Stopwatch.GetTimestamp();
		int last = Percent(from);
		float progress = 0f;

		while (progress < 1f) {
			await Task.Delay(FadeStepMs);

			if (fade != _fade || Percent(Player.GetVolume()) != last) return;

			progress = MathF.Min(1f, (float)Stopwatch.GetElapsedTime(started).TotalMilliseconds / FadeMs);
			float volume = float.Lerp(from, target, progress * progress * (3f - (2f * progress)));

			if (Percent(volume) == last) continue;

			last = Percent(volume);
			Player.SetVolume(volume);
		}
	}

	private void Save(bool save) {
		if (Track is not { } track) {
			Say("info", "Nothing is playing");
			return;
		}

		SavedItems.Set(track.Uri, save, () => Say("info", "Couldn't update Liked Songs"));
		Say(save ? "heart-filled" : "heart", save ? "Added to Liked Songs" : "Removed from Liked Songs", track.Name, track.CoverUrl);
	}

	private void Follow(bool follow) {
		if (Track is not { ArtistUris: [{ } uri, ..], Artists: [{ } name, ..] }) {
			Say("info", "Nothing is playing");
			return;
		}

		SavedItems.Set(uri, follow, () => Say("info", $"Couldn't update {name}"));
		Say(follow ? "saved" : "add-circle", follow ? "Following" : "Unfollowed", name);
	}

	private void OpenCurrent(string? uri, string name) {
		if (!Navigator.CanOpen(uri)) {
			Say("info", "Nothing to open");
			return;
		}

		Navigator.Open?.Invoke(uri!);
		Say("chevron-right", name);
	}

	private async Task FindAsync(VoiceCommand command) {
		try {
			Entity? found = await Task.Run(() => FindAsync(command.Text, command.Kind));

			Host.Post(() => {
				if (found is null) Say("info", "Couldn't find that", command.Text);
				else Use(command, found);
			});
		}
		catch (Exception exception) {
			Log.Write($"Voice: {exception.Message}");
			Host.Post(() => Say("info", "Spotify didn't answer", command.Text));
		}
	}

	private void Use(VoiceCommand command, Entity found) {
		switch (command.Action) {
			case VoiceAction.Queue:
				Player.AddToQueue(found.Uri);
				Say("queue", "Added to queue", found.Name, found.ImageUrl);
				break;
			case VoiceAction.Open:
				Open?.Invoke(found);
				Say("chevron-right", found.Name, string.Empty, found.ImageUrl);
				break;
			default:
				if (command.Shuffled) Player.SetShuffle(true);

				Player.Play(found.Uri);
				Say("play", found.Name, found.Subtitle, found.ImageUrl);
				break;
		}
	}

	private async Task PlayLikedAsync(bool shuffled) {
		try {
			Collection liked = await Task.Run(static () => Catalog.GetCollectionAsync(LikedSongs, 0, LikedPageSize, CancellationToken.None));
			string[] uris = [.. liked.Tracks.Where(static track => track.Playable).Select(static track => track.Uri)];

			Host.Post(() => {
				if (uris.Length == 0) {
					Say("info", "No liked songs yet");
					return;
				}

				if (shuffled) Player.SetShuffle(true);

				Player.PlayContext(LikedSongs, shuffled ? uris[Random.Shared.Next(uris.Length)] : uris[0], uris);
				Say("heart-filled", "Liked Songs", shuffled ? "Shuffled" : string.Empty);
			});
		}
		catch (Exception exception) {
			Log.Write($"Voice: {exception.Message}");
			Host.Post(() => Say("info", "Spotify didn't answer", "Liked Songs"));
		}
	}

	private static async Task<Entity?> FindAsync(string text, EntityKind? kind) {
		string name = text.StartsWith("my ", StringComparison.Ordinal) ? text[3..] : text;
		bool mine = kind == EntityKind.Playlist || name.Length != text.Length;
		Task<Entity?> library = FindInLibraryAsync(name, kind, mine ? SameName : CertainName);
		Task<SearchResults> search = Catalog.SearchAsync(name, CancellationToken.None);

		if (await library is { } own) {
			_ = search.ContinueWith(static failed => failed.Exception, TaskContinuationOptions.OnlyOnFaulted);
			return own;
		}

		SearchResults results = await search;

		return kind switch {
			EntityKind.Artist => First(results.Artists),
			EntityKind.Album => First(results.Albums),
			EntityKind.Playlist => First(results.Playlists),
			EntityKind.Track => First(results.Tracks),
			_ => null,
		} ?? (results.Top is { Kind: EntityKind.Track or EntityKind.Artist or EntityKind.Album or EntityKind.Playlist } top ? top : First(results.Tracks) ?? First(results.Artists) ?? First(results.Albums) ?? First(results.Playlists));
	}

	private static Entity? First(Entity[] entities) => entities.Length > 0 ? entities[0] : null;

	private static async Task<Entity?> FindInLibraryAsync(string name, EntityKind? kind, float needed) {
		LibraryItem? best = null;

		for (int page = 0; page < LibraryPages; page++) {
			LibraryPage library = await Catalog.GetLibraryAsync([], null, page * LibraryPageSize, LibraryPageSize, CancellationToken.None);

			foreach (LibraryItem item in library.Items) {
				if (KindOf(item.Kind) is not { } itemKind || kind is { } wanted && wanted != itemKind) continue;

				float score = Similarity.Of(name, item.Name);

				if (score < needed) continue;

				needed = score + 0.001f;
				best = item;
			}

			if ((page + 1) * LibraryPageSize >= library.Total) break;
		}

		return best is null ? null : new Entity(KindOf(best.Kind)!.Value, best.Uri, best.Name, best.Subtitle, best.ImageUrl, TimeSpan.Zero);
	}

	private static EntityKind? KindOf(LibraryKind kind) => kind switch {
		LibraryKind.Playlist => EntityKind.Playlist,
		LibraryKind.Album => EntityKind.Album,
		LibraryKind.Artist => EntityKind.Artist,
		_ => null,
	};

	private async Task AddToPlaylistAsync(string name) {
		if (Track is not { } track) {
			Say("info", "Nothing is playing");
			return;
		}

		try {
			LibraryOption? target = await Task.Run(async () => {
				LibraryOption[] playlists = await Catalog.GetEditablePlaylistsAsync(track.Uri, CancellationToken.None);
				LibraryOption? closest = playlists.MaxBy(playlist => Similarity.Of(name, playlist.Name));

				if (closest is null || Similarity.Of(name, closest.Name) < SameName) return null;

				await Catalog.AddToPlaylistAsync(closest.Id, [track.Uri], CancellationToken.None);
				return closest;
			});

			Host.Post(() => {
				if (target is null) Say("info", "No playlist called that", name);
				else Say("add-circle", $"Added to {target.Name}", track.Name, track.CoverUrl);
			});
		}
		catch (Exception exception) {
			Log.Write($"Voice: {exception.Message}");
			Host.Post(() => Say("info", "Couldn't add it to the playlist", name));
		}
	}
}
