using System.Globalization;

using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Theming;

namespace Tempo.Shell.Pages;

public sealed class ProfileView : ScrollPage
{
	private const float BannerHeight = 300f;
	private const float AvatarSize = 232f;

	private readonly PageKit _kit;
	private HeaderImage? _headerImage;

	private HeaderImage _header => _headerImage ??= new HeaderImage(this);

	private ProfilePage? _profile;
	private Color? _tint;
	private string _playlistCount = string.Empty;
	private string _followerCount = string.Empty;
	private string _followingCount = string.Empty;
	private Entity[] _topArtists = [];
	private TrackItem[] _topTracks = [];
	private int _selected = -1;
	private CancellationTokenSource? _load;
	private string? _status;

	public ProfileView(Action<Entity> open) => _kit = new PageKit(this, open);

	public string? Uri { get; private set; }

	public void Open(string uri) {
		if (uri == Uri && _status is null) return;

		Uri = uri;
		_profile = null;
		_topArtists = [];
		_topTracks = [];
		_selected = -1;
		_status = "Loading...";
		ScrollToTop();

		CancellationTokenSource load = new();
		Interlocked.Exchange(ref _load, load)?.Cancel();

		_ = Task.Run(async () => {
			try {
				Task<ProfilePage> profileTask = Content.GetProfilePageAsync(uri, load.Token);
				Task<Entity?> meTask = Catalog.GetProfileAsync(load.Token);
				ProfilePage profile = await profileTask;
				(Entity[] Artists, Entity[] Tracks) top = ([], []);

				try {
					if ((await meTask)?.Uri == uri) top = await Catalog.GetTopContentAsync(load.Token);
				}
				catch (Exception exception) when (exception is not OperationCanceledException) {
					Tempo.Core.Log.Write($"Top content failed: {exception.Message}");
				}

				Color? tint = null;

				if (profile.ImageUrl is { } avatarUrl && await Images.GetPathAsync(avatarUrl) is { } avatarPath) tint = Renders.ExtractSeedColor(avatarPath);

				TrackItem[] tracks = [.. top.Tracks.Select((track, index) => PageKit.Item(track, index + 1))];

				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_tint = tint;
					_profile = profile;
					_playlistCount = $"{profile.PublicPlaylistCount.ToString("N0", CultureInfo.InvariantCulture)} Public Playlists";
					_followerCount = $"{profile.FollowerCount.ToString("N0", CultureInfo.InvariantCulture)} Followers";
					_followingCount = $"{profile.FollowingCount.ToString("N0", CultureInfo.InvariantCulture)} Following";
					_topArtists = top.Artists;
					_topTracks = tracks;
					_status = null;
					Refresh();
				});
			}
			catch (OperationCanceledException) when (load.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_status = $"Couldn't load this profile: {exception.Message}";
					Refresh();
				});
			}
		});
	}

	private void PlayTrack(int index) {
		if (index < 0 || index >= _topTracks.Length) return;

		_selected = index;
		Playback.Toggle(_topTracks[index].Uri);
		Refresh();
	}

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		float scale = Scale;
		_kit.Begin();

		if (_profile is not { } profile) {
			painter.Text(painter.GetUi(14f), _status ?? string.Empty, _kit.Left, top + _kit.Left, 32f * scale, Theme.DescriptionForeground);
			_kit.End();
			return 0f;
		}

		float y = PaintHeader(painter, profile, top, scale);
		y = _kit.Cards(painter, "Top artists this month", "Only visible to you", _topArtists, y, entity => entity.Subtitle);

		if (_topTracks.Length > 0) {
			y = _kit.Title(painter, "Top tracks this month", "Only visible to you", y);
			y = _kit.Tracks(_topTracks, y, PlayTrack, _selected, index => {
				_selected = index;
				Refresh();
			}, albumAt: 0.55f) + (24f * scale);
		}

		y = _kit.Cards(painter, "Public Playlists", null, profile.Playlists, y, entity => entity.Subtitle);
		y = _kit.Cards(painter, "Following", null, profile.Following, y, entity => entity.Subtitle);
		y = _kit.Cards(painter, "Followers", null, profile.Followers, y, entity => entity.Subtitle);

		_kit.End();
		return y + (48f * scale);
	}

	private float PaintHeader(Canvas painter, ProfilePage profile, float top, float scale) {
		float height = BannerHeight * scale;
		Color tint = _tint ?? Theme.Accent;

		painter.Header(_header, profile.ImageUrl, 0f, top, Wide, height, tint.WithAlpha(0.45f));
		painter.FillRectangle(0f, top + height, Wide, 232f * scale, tint.WithAlpha(0.12f));

		float avatar = AvatarSize * scale;
		float avatarX = _kit.Left;
		float avatarY = top + height - avatar - _kit.Left;

		if (profile.ImageUrl is not null) painter.Image(profile.ImageUrl, avatarX, avatarY, avatar, avatar, avatar / 2f);
		else {
			painter.FillCircle(avatarX + (avatar / 2f), avatarY + (avatar / 2f), avatar / 2f, Theme.ButtonSecondaryBackground);
			painter.Icon("friends", avatarX + (avatar / 2f), avatarY + (avatar / 2f), avatar * 0.4f, Theme.DescriptionForeground);
		}

		float textX = avatarX + avatar + _kit.Left;
		float textWidth = Wide - _kit.Left - textX;
		painter.Text(painter.GetUi(13f), "Profile", textX, avatarY + (avatar * 0.22f), 20f * scale, Theme.Foreground);

		ITextFont title = PageKit.TitleFont(painter, profile.Name, textWidth, [96f, 72f, 56f, 44f, 32f]);
		painter.Text(title, profile.Name, textX, avatarY + (avatar * 0.22f) + (22f * scale), title.GetLineHeight(), Theme.Foreground);

		ITextFont meta = painter.GetUi(13f);
		float metaY = avatarY + avatar - (24f * scale);
		float x = textX;
		float line = 24f * scale;

		if (profile.PublicPlaylistCount > 0) {
			painter.Text(meta, _playlistCount, x, metaY, line, Theme.Foreground);
			x = Dot(painter, meta, x + meta.Measure(_playlistCount), metaY, line);
		}

		x += _kit.Link(_followerCount, () => ShowAll?.Invoke(ShelfRequest.Of("Followers", profile.Followers, static entity => entity.Subtitle)), x, metaY, line, strong: false, bright: true);
		x = Dot(painter, meta, x, metaY, line);
		_kit.Link(_followingCount, () => ShowAll?.Invoke(ShelfRequest.Of("Following", profile.Following, static entity => entity.Subtitle)), x, metaY, line, strong: false, bright: true);

		return top + height + (72f * scale);
	}

	private static float Dot(Canvas painter, ITextFont font, float x, float y, float height) {
		painter.Text(font, " • ", x, y, height, Theme.Foreground);
		return x + font.Measure(" • ");
	}
}
