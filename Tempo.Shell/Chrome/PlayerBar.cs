using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Core;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Chrome;

public sealed class PlayerBar : Panel
{
	private const float CoverSize = 56f;
	private const float ControlSize = 32f;
	private const float ControlGap = 10f;
	private const float ProgressMaxWidth = 460f;
	private const float VolumeWidth = 96f;
	private const float SideIcon = 18f;
	private const float VolumeStep = 0.05f;
	private const int TickMs = 250;
	private const int KeyVolumeStep = 1;
	private const float ElapsedWidth = 64f;

	private readonly GlyphButton _save;
	private readonly GlyphButton _shuffle = new("shuffle", 18f, () => Player.SetShuffle(!Player.GetShuffle())) { Tip = "Enable shuffle" };
	private readonly GlyphButton _previous = new("previous", 18f, () => Player.Previous()) { Foreground = Theme.Foreground, Tip = "Previous" };
	private readonly GlyphButton _play = new("play", 22f, () => TogglePlay()) { Foreground = Theme.Foreground, Tip = "Play" };
	private readonly GlyphButton _next = new("next", 18f, () => Player.Next()) { Foreground = Theme.Foreground, Tip = "Next" };
	private readonly GlyphButton _repeat = new("repeat", 18f, static () => Player.SetRepeat(Player.GetRepeat() switch { RepeatMode.Off => RepeatMode.Context, RepeatMode.Context => RepeatMode.Track, _ => RepeatMode.Off })) { Tip = "Enable repeat" };
	private readonly GlyphButton _jump = new("dj", SideIcon, static () => Player.Jump()) { Tip = "Let DJ pick" };
	private readonly GlyphButton _lyrics;
	private readonly GlyphButton _queue;
	private readonly GlyphButton _devices;
	private readonly GlyphButton _volume;
	private readonly GlyphButton _mini = new("miniplayer", SideIcon) { Tip = "Open Miniplayer" };
	private readonly GlyphButton _fullscreen = new("fullscreen", SideIcon) { Tip = "Full screen" };

	private readonly Slider _progress = new();
	private readonly Slider _volumeBar = new() { Live = true };

	private bool _ticking;
	private float _mutedVolume;

	private readonly Links _links;

	public PlayerBar(Action toggleQueue, Action toggleLyrics) {
		_lyrics = new GlyphButton("lyrics", SideIcon, toggleLyrics) { Tip = "Lyrics" };
		_links = new Links(this);
		_devices = new GlyphButton("devices", SideIcon, () => ContextMenus.Devices(this, _devices!.X, -8f * Scale)) { Tip = "Connect to a device" };
		_queue = new GlyphButton("queue", SideIcon, toggleQueue) { Tip = "Queue" };
		_volume = new GlyphButton("volume", SideIcon, ToggleMute) { Tip = "Mute" };
		_save = new GlyphButton("add-circle", 16f, ToggleSave) { Tip = "Add to Liked Songs" };

		foreach (GlyphButton button in (ReadOnlySpan<GlyphButton>)[_save, _shuffle, _previous, _play, _next, _repeat, _jump, _lyrics, _queue, _devices, _volume, _mini, _fullscreen]) AddChild(button);

		_progress.Changed = value => {
			if (Player.GetTrack() is { } track) Player.Seek(track.Duration * value);
		};
		_progress.Source = static () => Player.GetTrack() is { Duration.Ticks: > 0 } track ? (float)Math.Clamp(Player.GetPosition() / track.Duration, 0d, 1d) : 0f;
		_volumeBar.Source = Player.GetVolume;
		_volumeBar.Changing = Player.SetVolume;
		_volumeBar.Changed = Player.SetVolume;
		_volumeBar.Wheel = static (value, delta) => MathF.Round((value + (MathF.Sign(delta) * VolumeStep)) / VolumeStep) * VolumeStep;
		AddChild(_progress);
		AddChild(_volumeBar);
	}

	private static void TogglePlay() {
		if (Player.GetState() == PlaybackState.Stopped && Player.GetTrack() is { } track) Player.Play(track.Uri);
		else Player.TogglePause();
	}

	private void ToggleSave() {
		if (Player.GetTrack() is not { } track) return;

		string uri = track.Uri;
		bool saved = _saved = !_saved;
		Repaint();

		SavedItems.Set(uri, saved, () => {
			if (_savedFor != uri) return;

			_saved = !saved;
			Repaint();
		});
	}

	private void CheckSaved(string uri) {
		_savedFor = uri;
		_saved = false;

		_ = Task.Run(async () => {
			try {
				bool saved = (await Catalog.AreSavedAsync([uri], CancellationToken.None)) is [true];

				Host.Post(() => {
					if (_savedFor != uri) return;

					_saved = saved;
					Repaint();
				});
			}
			catch (Exception exception) {
				Log.Write($"Saved check: {exception.Message}");
			}
		});
	}

	public static void StepVolume(int direction) => Player.SetVolume((MathF.Round(Player.GetVolume() * 100f) + (direction * KeyVolumeStep)) / 100f);

	public void ToggleMute() {
		float current = Player.GetVolume();

		if (current > 0f) {
			_mutedVolume = current;
			Player.SetVolume(0f);
		}
		else Player.SetVolume(_mutedVolume > 0f ? _mutedVolume : 0.5f);
	}

	private float ProgressWidth => MathF.Min(ProgressMaxWidth * Scale, Wide * 0.36f);

	private float ProgressLeft => (Wide - ProgressWidth) / 2f;

	private float ProgressCentreY => Tall - (20f * Scale);

	public override void OnTick() {
		if (Player.GetState() != PlaybackState.Playing && !_progress.Dragging) {
			Ui?.RemoveTickSignal(this);
			_ticking = false;
		}

		int second = (int)ShownPosition.TotalSeconds;
		int fill = (int)MathF.Round(_progress.DisplayValue * ProgressWidth);

		if (second != _shownSecond) RepaintElapsed(second);

		if (fill != _shownFill) RepaintFill(fill);
	}

	private int _shownSecond = -1;
	private int _shownFill = -1;

	private TimeSpan ShownPosition => _progress.Dragging && Player.GetTrack() is { } track ? track.Duration * _progress.DisplayValue : Player.GetPosition();

	private void RepaintElapsed(int second) {
		float scale = Scale;
		_shownSecond = second;
		Repaint(ProgressLeft - ((12f + ElapsedWidth) * scale), ProgressCentreY - (8f * scale), ElapsedWidth * scale, 16f * scale);
	}

	private void RepaintFill(int fill) {
		_shownFill = fill;
		_progress.Repaint();
	}

	public void PositionChanged() {
		RepaintElapsed(-1);
		RepaintFill(-1);
	}

	public void VolumeChanged() {
		float scale = Scale;
		float right = _volumeBar.X + _volumeBar.Wide;
		_volume.Repaint();
		_volumeBar.Repaint();
		Repaint(right, (Tall / 2f) - (10f * scale), _mini.X - right, 20f * scale);
	}

	private void SyncTicking() {
		if (_ticking || Player.GetState() != PlaybackState.Playing) return;

		_ticking = true;
		Ui?.AddTickSignal(this, TickMs);
	}

	public override void OnCursorMoved(float x, float y) {
		_links.Hover(x, y);
		Cursor = _links.IsHovering ? CursorCode.Hand : CursorCode.Arrow;
	}

	public override void OnCursorExited() {
		_links.Exit();
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button == MouseButton.Right && Player.GetTrack() is { } track && x <= ((Lucid.PlayerPadding + CoverSize + 12f) * Scale) + _textWidth) {
			ContextMenus.Track(this, x, y, track.Uri, track.Artists, track.ArtistUris, track.AlbumUri);
			return true;
		}

		return button == MouseButton.Left && _links.Press(x, y);
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) => _links.Release(x, y);

	public override void PerformLayout() {
		float scale = Scale;
		float control = ControlSize * scale;
		float gap = ControlGap * scale;
		float centreX = Wide / 2f;
		float controlsY = 12f * scale;

		_play.SetBounds(centreX - (control / 2f), controlsY, control, control);
		_previous.SetBounds(_play.X - gap - control, controlsY, control, control);
		_shuffle.SetBounds(_previous.X - gap - control, controlsY, control, control);
		_next.SetBounds(_play.X + control + gap, controlsY, control, control);
		_repeat.SetBounds(_next.X + control + gap, controlsY, control, control);

		float side = 30f * scale;
		float y = (Tall - side) / 2f;
		float right = Wide - (12f * scale);

		_fullscreen.SetBounds(right - side, y, side, side);
		_mini.SetBounds(_fullscreen.X - side - (4f * scale), y, side, side);

		float percent = 40f * scale;
		float volumeRight = _mini.X - (8f * scale) - percent;
		_volume.SetBounds(volumeRight - (VolumeWidth * scale) - (4f * scale) - side, y, side, side);
		_devices.SetBounds(_volume.X - side - (4f * scale), y, side, side);
		_queue.SetBounds(_devices.X - side - (4f * scale), y, side, side);
		_lyrics.SetBounds(_queue.X - side - (4f * scale), y, side, side);
		_jump.SetBounds(_lyrics.X - side - (4f * scale), y, side, side);

		float inset = 6f * scale;
		float hit = 20f * scale;
		_volumeBar.SetBounds(_volume.X + _volume.Wide + (4f * scale) - inset, (Tall - hit) / 2f, (VolumeWidth * scale) + (inset * 2f), hit);
		_progress.SetBounds(ProgressLeft - inset, ProgressCentreY - (hit / 2f), ProgressWidth + (inset * 2f), hit);

		float small = 24f * scale;
		float textX = (Lucid.PlayerPadding + CoverSize + 12f) * scale;
		float limit = _shuffle.X - (32f * scale) - (2f * small) - (10f * scale);
		float previous = _textWidth;
		_textWidth = MathF.Max(0f, MathF.Min(MeasureText(), limit - textX));

		if (_textWidth != previous) Repaint(textX, 0f, MathF.Max(_textWidth, previous), Tall);

		_save.SetBounds(textX + _textWidth + (8f * scale), (Tall - small) / 2f, small, small);
	}

	private float _textWidth;
	private bool _saved;
	private string? _savedFor;
	private TrackInfo? _laidOutTrack;
	private string? _laidOutQuality;

	private float MeasureText() {
		if (Ui?.GetFonts() is not { } fonts || Player.GetTrack() is not { } track) return 0f;

		float title = fonts.GetUi(13f).Measure(track.Name);
		float artists = fonts.GetUi(11f).Measure(string.Join(", ", track.Artists));
		float quality = Player.GetQuality() is { } text ? fonts.GetUi(11f).Measure(text) : 0f;
		return MathF.Max(title, MathF.Max(artists, quality));
	}

	private static int Wrap(ITextFont font, string text, float width, Span<Range> lines) {
		int count = 0;
		int start = 0;

		while (start < text.Length && count < lines.Length) {
			if (count == lines.Length - 1 || font.Measure(text.AsSpan(start)) <= width) {
				lines[count++] = start..text.Length;
				break;
			}

			int end = start;
			int lastBreak = -1;

			while (end < text.Length && font.Measure(text.AsSpan(start, end - start + 1)) <= width) {
				if (text[end] == ' ') lastBreak = end;

				end++;
			}

			int cut = lastBreak > start ? lastBreak : Math.Max(end, start + 1);
			lines[count++] = start..cut;
			start = cut;

			while (start < text.Length && text[start] == ' ') start++;
		}

		return count;
	}

	public override void PaintBackground(IPainter painter) {
		float scale = Scale;
		painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, Lucid.Radius * scale, Theme.PlayerBackground);
		painter.StrokeRoundedRectangle(ScreenX + 0.5f, ScreenY + 0.5f, Wide - 1f, Tall - 1f, Lucid.Radius * scale, Lucid.BorderThickness * scale, Theme.CardBorder);
	}

	public override void Paint(IPainter painter) {
		SyncTicking();

		PlaybackState state = Player.GetState();
		TrackInfo? track = Player.GetTrack();

		_play.Icon = state == PlaybackState.Playing ? "pause" : "play";
		_volume.Icon = Player.GetVolume() <= 0f ? "mute" : "volume";
		_shuffle.Active = Player.GetShuffle();
		_shuffle.Tip = _shuffle.Active ? "Disable shuffle" : "Enable shuffle";
		RepeatMode repeat = Player.GetRepeat();
		_repeat.Active = repeat != RepeatMode.Off;
		_repeat.Icon = repeat == RepeatMode.Track ? "repeat-one" : "repeat";
		_repeat.Tip = repeat switch { RepeatMode.Off => "Enable repeat", RepeatMode.Context => "Enable repeat one", _ => "Disable repeat" };
		_jump.Visible = Player.CanJump();
		_play.Tip = state == PlaybackState.Playing ? "Pause" : "Play";
		_volume.Tip = Player.GetVolume() <= 0f ? "Unmute" : "Mute";
		_save.Visible = track is not null;

		if (track is not null && track.Uri != _savedFor) CheckSaved(track.Uri);

		_save.Icon = _saved ? "saved" : "add-circle";
		_save.Active = _saved;
		_save.Tip = _saved ? "Remove from Liked Songs" : "Add to Liked Songs";

		float scale = Scale;
		float cover = CoverSize * scale;
		float coverX = ScreenX + (Lucid.PlayerPadding * scale);
		float coverY = ScreenY + ((Tall - cover) / 2f);

		Images.Draw(painter, track?.CoverUrl, coverX, coverY, cover, cover, Lucid.Radius * scale, this);

		string? quality = track is null ? null : Player.GetQuality();

		if (!ReferenceEquals(track, _laidOutTrack) || quality != _laidOutQuality) {
			_laidOutTrack = track;
			_laidOutQuality = quality;
			InvalidateLayout();
		}

		float textX = coverX + cover + (12f * scale);
		float textWidth = track is null ? MathF.Max(0f, ScreenX + _shuffle.X - (32f * scale) - textX) : MathF.Max(_textWidth, 1f);
		float line = 16f * scale;
		ITextFont titleFont = painter.GetUi(13f);
		string title = track?.Name ?? "Nothing playing";
		Span<Range> titleLines = stackalloc Range[2];
		int titleCount = Wrap(titleFont, title, textWidth, titleLines);
		int lineCount = titleCount + 1 + (quality is null ? 0 : 1);
		float lineTop = ScreenY + ((Tall - (lineCount * line)) / 2f);

		painter.PushClip(textX, ScreenY, textWidth + scale, Tall);

		_links.Clear();

		for (int i = 0; i < titleCount; i++) _links.Draw(painter, titleFont, title.AsSpan()[titleLines[i]], track?.AlbumUri, textX, lineTop + (i * line), line, Theme.Foreground);

		float y = lineTop + (titleCount * line);

		if (track is not null) _links.DrawList(painter, painter.GetUi(11f), track.Artists, track.ArtistUris, string.Empty, textX, y, line, Theme.DescriptionForeground);
		else Draw.Text(painter, painter.GetUi(11f), Subtitle(state), textX, y, line, Theme.DescriptionForeground);

		if (quality is not null) Draw.Text(painter, painter.GetUi(11f), quality, textX, y + line, line, Theme.Accent);

		painter.PopClip();

		TimeSpan duration = track?.Duration ?? TimeSpan.Zero;
		TimeSpan position = ShownPosition;

		_progress.Enabled = track is not null;

		float progressX = ScreenX + ProgressLeft;
		float progressY = ScreenY + ProgressCentreY;
		float width = ProgressWidth;
		ITextFont time = painter.GetUi(11f);
		ReadOnlySpan<char> elapsed = MainView.Format(position, stackalloc char[16]);
		ReadOnlySpan<char> total = MainView.Format(duration, stackalloc char[16]);

		Draw.Text(painter, time, elapsed, progressX - time.Measure(elapsed) - (12f * scale), progressY - (8f * scale), 16f * scale, Theme.DescriptionForeground);
		Draw.Text(painter, time, total, progressX + width + (12f * scale), progressY - (8f * scale), 16f * scale, Theme.DescriptionForeground);

		float volumeX = ScreenX + _volumeBar.X + (6f * scale);

		Span<char> percent = stackalloc char[5];
		int volume = (int)MathF.Round(Player.GetVolume() * 100f);
		volume.TryFormat(percent, out int written);
		percent[written++] = '%';
		Draw.Text(painter, painter.GetUi(12f), percent[..written], volumeX + (VolumeWidth * scale) + (12f * scale), ScreenY, Tall, Theme.DescriptionForeground);
	}

	private static string Subtitle(PlaybackState state) {
		if (Session.GetState() is SessionState.Connecting or SessionState.SigningIn) return Status();

		return state == PlaybackState.Loading ? "Loading..." : string.Empty;
	}

	private static string Status() => Session.GetState() switch {
		SessionState.Connecting => "Connecting...",
		SessionState.SigningIn => "Signing in...",
		SessionState.Failed => Session.GetError() ?? "Sign-in failed",
		_ => "Offline",
	};
}
