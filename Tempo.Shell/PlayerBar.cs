using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell;

public sealed class PlayerBar : Panel
{
	private const float CoverSize = 56f;
	private const float ControlSize = 32f;
	private const float ControlGap = 10f;
	private const float ProgressMaxWidth = 460f;
	private const float ProgressHeight = 8f;
	private const float VolumeWidth = 96f;
	private const float SideIcon = 18f;
	private const float VolumeStep = 0.05f;
	private const int TickMs = 250;

	private enum Drag : byte
	{
		None,
		Progress,
		Volume,
	}

	private readonly GlyphButton _hide = new("dismiss", 14f);
	private readonly GlyphButton _save = new("add", 16f);
	private readonly GlyphButton _shuffle = new("shuffle", 18f, () => Player.SetShuffle(!Player.GetShuffle()));
	private readonly GlyphButton _previous = new("previous", 18f, () => Player.Previous()) { Foreground = Theme.Foreground };
	private readonly GlyphButton _play = new("play", 22f, () => TogglePlay()) { Foreground = Theme.Foreground };
	private readonly GlyphButton _next = new("next", 18f, () => Player.Next()) { Foreground = Theme.Foreground };
	private readonly GlyphButton _repeat = new("repeat", 18f);
	private readonly GlyphButton _lyrics = new("lyrics", SideIcon);
	private readonly GlyphButton _queue;
	private readonly GlyphButton _devices = new("devices", SideIcon);
	private readonly GlyphButton _volume;
	private readonly GlyphButton _mini = new("restore", SideIcon);
	private readonly GlyphButton _fullscreen = new("maximize", SideIcon);

	private bool _ticking;
	private Drag _drag;
	private float _dragValue;
	private float _mutedVolume;
	private bool _hoverProgress;
	private bool _hoverVolume;

	public PlayerBar(Action toggleQueue) {
		_queue = new GlyphButton("queue", SideIcon, toggleQueue);
		_volume = new GlyphButton("volume", SideIcon, ToggleMute);

		foreach (GlyphButton button in (ReadOnlySpan<GlyphButton>)[_hide, _save, _shuffle, _previous, _play, _next, _repeat, _lyrics, _queue, _devices, _volume, _mini, _fullscreen]) AddChild(button);
	}

	private static void TogglePlay() {
		if (Player.GetState() == PlaybackState.Stopped && Player.GetTrack() is { } track) Player.Play(track.Uri);
		else Player.TogglePause();
	}

	private void ToggleMute() {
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

	private float VolumeLeft => _volume.X + _volume.Wide + (4f * Scale);

	private bool OverProgress(float x, float y) => MathF.Abs(y - ProgressCentreY) <= 8f * Scale && x >= ProgressLeft - (4f * Scale) && x <= ProgressLeft + ProgressWidth + (4f * Scale);

	private bool OverVolume(float x, float y) => MathF.Abs(y - (Tall / 2f)) <= 10f * Scale && x >= VolumeLeft - (4f * Scale) && x <= VolumeLeft + (VolumeWidth * Scale) + (4f * Scale);

	public override void OnTick() {
		if (Player.GetState() != PlaybackState.Playing && _drag == Drag.None) {
			Ui?.RemoveTickSignal(this);
			_ticking = false;
		}

		Repaint();
	}

	private void SyncTicking() {
		if (_ticking || Player.GetState() != PlaybackState.Playing) return;

		_ticking = true;
		Ui?.AddTickSignal(this, TickMs);
	}

	public override void OnCursorMoved(float x, float y) {
		if (_drag != Drag.None) {
			UpdateDrag(x);
			return;
		}

		bool progress = OverProgress(x, y);
		bool volume = OverVolume(x, y);

		if (progress == _hoverProgress && volume == _hoverVolume) return;

		_hoverProgress = progress;
		_hoverVolume = volume;
		Repaint();
	}

	public override void OnCursorExited() {
		_hoverProgress = false;
		_hoverVolume = false;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return false;

		if (OverProgress(x, y) && Player.GetTrack() is not null) _drag = Drag.Progress;
		else if (OverVolume(x, y)) _drag = Drag.Volume;
		else return false;

		Ui?.SetMouseCapture(this);
		UpdateDrag(x);
		return true;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (_drag == Drag.None) return false;

		UpdateDrag(x);

		if (_drag == Drag.Progress && Player.GetTrack() is { } track) Player.Seek(track.Duration * _dragValue);

		_drag = Drag.None;
		Ui?.SetMouseCapture(null);
		Repaint();
		return true;
	}

	public override bool OnMouseWheeled(int delta, float x, float y) {
		if (x < _volume.X || x > VolumeLeft + ((VolumeWidth + 48f) * Scale)) return false;

		Player.SetVolume(MathF.Round((Player.GetVolume() + (MathF.Sign(delta) * VolumeStep)) / VolumeStep) * VolumeStep);
		return true;
	}

	private void UpdateDrag(float x) {
		if (_drag == Drag.Progress) _dragValue = Math.Clamp((x - ProgressLeft) / ProgressWidth, 0f, 1f);
		else if (_drag == Drag.Volume) {
			_dragValue = Math.Clamp((x - VolumeLeft) / (VolumeWidth * Scale), 0f, 1f);
			Player.SetVolume(_dragValue);
		}

		Repaint();
	}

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

		float small = 24f * scale;
		float textX = (Lucid.PlayerPadding + CoverSize + 12f) * scale;
		float limit = _shuffle.X - (32f * scale) - (2f * small) - (10f * scale);
		_textWidth = MathF.Max(0f, MathF.Min(MeasureText(), limit - textX));

		_hide.SetBounds(textX + _textWidth + (8f * scale), (Tall - small) / 2f, small, small);
		_save.SetBounds(_hide.X + small + (2f * scale), _hide.Y, small, small);
	}

	private float _textWidth;
	private string? _laidOutFor;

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
		_hide.Visible = track is not null;
		_save.Visible = track is not null;

		float scale = Scale;
		float cover = CoverSize * scale;
		float coverX = ScreenX + (Lucid.PlayerPadding * scale);
		float coverY = ScreenY + ((Tall - cover) / 2f);

		Images.Draw(painter, track?.CoverUrl, coverX, coverY, cover, cover, 4f * scale, this);

		string layoutKey = track is null ? string.Empty : $"{track.Uri}|{track.Name}|{string.Join(", ", track.Artists)}|{Player.GetQuality()}";

		if (layoutKey != _laidOutFor) {
			_laidOutFor = layoutKey;
			InvalidateLayout();
		}

		float textX = coverX + cover + (12f * scale);
		float textWidth = track is null ? MathF.Max(0f, ScreenX + _shuffle.X - (32f * scale) - textX) : MathF.Max(_textWidth, 1f);
		float line = 16f * scale;
		ITextFont titleFont = painter.GetUi(13f);
		string title = track?.Name ?? "Nothing playing";
		Span<Range> titleLines = stackalloc Range[2];
		int titleCount = Wrap(titleFont, title, textWidth, titleLines);
		string? quality = track is null ? null : Player.GetQuality();
		int lineCount = titleCount + 1 + (quality is null ? 0 : 1);
		float lineTop = ScreenY + ((Tall - (lineCount * line)) / 2f);

		painter.PushClip(textX, ScreenY, textWidth + scale, Tall);

		for (int i = 0; i < titleCount; i++) Draw.Text(painter, titleFont, title.AsSpan()[titleLines[i]], textX, lineTop + (i * line), line, Theme.Foreground);

		float y = lineTop + (titleCount * line);
		Draw.Text(painter, painter.GetUi(11f), Subtitle(track, state), textX, y, line, IsError() ? Theme.ErrorForeground : Theme.DescriptionForeground);

		if (quality is not null) Draw.Text(painter, painter.GetUi(11f), quality, textX, y + line, line, Theme.Accent);

		painter.PopClip();

		TimeSpan duration = track?.Duration ?? TimeSpan.Zero;
		TimeSpan position = _drag == Drag.Progress ? duration * _dragValue : Player.GetPosition();
		float progress = duration > TimeSpan.Zero ? (float)Math.Clamp(position / duration, 0d, 1d) : 0f;

		float progressX = ScreenX + ProgressLeft;
		float progressY = ScreenY + ProgressCentreY;
		float width = ProgressWidth;
		ITextFont time = painter.GetUi(11f);
		string elapsed = MainView.Format(position);
		string total = MainView.Format(duration);

		Draw.Text(painter, time, elapsed, progressX - time.Measure(elapsed) - (12f * scale), progressY - (8f * scale), 16f * scale, Theme.DescriptionForeground);
		Draw.Text(painter, time, total, progressX + width + (12f * scale), progressY - (8f * scale), 16f * scale, Theme.DescriptionForeground);
		Slider(painter, progressX, progressY, width, ProgressHeight * scale, progress, _hoverProgress || _drag == Drag.Progress, scale);

		float volumeX = ScreenX + VolumeLeft;
		float volumeY = ScreenY + (Tall / 2f);
		Slider(painter, volumeX, volumeY, VolumeWidth * scale, ProgressHeight * scale, Player.GetVolume(), _hoverVolume || _drag == Drag.Volume, scale);

		Span<char> percent = stackalloc char[5];
		int volume = (int)MathF.Round(Player.GetVolume() * 100f);
		volume.TryFormat(percent, out int written);
		percent[written++] = '%';
		Draw.Text(painter, painter.GetUi(12f), percent[..written], volumeX + (VolumeWidth * scale) + (12f * scale), ScreenY, Tall, Theme.DescriptionForeground);
	}

	private static bool IsError() => Session.GetState() == SessionState.Failed || (Player.GetSetupMessage() is null && Player.GetError() is not null);

	private static string Subtitle(TrackInfo? track, PlaybackState state) {
		if (Session.GetState() != SessionState.Connected) return Status();

		if (Player.GetSetupMessage() is { } setup) return setup;

		if (Player.GetError() is { } error) return error;

		if (track is null) return state == PlaybackState.Loading ? "Loading..." : $"Signed in as {Session.GetUsername()}";

		return string.Join(", ", track.Artists);
	}

	private static string Status() => Session.GetState() switch {
		SessionState.Connecting => "Connecting...",
		SessionState.SigningIn => "Signing in...",
		SessionState.Failed => Session.GetError() ?? "Sign-in failed",
		_ => "Offline",
	};

	private static void Slider(IPainter painter, float x, float centreY, float width, float height, float value, bool hot, float scale) {
		float top = centreY - (height / 2f);
		float radius = height / 2f;

		painter.FillRoundedRectangle(x, top, width, height, radius, Theme.SliderTrack);

		if (value > 0f) painter.FillRoundedRectangle(x, top, MathF.Max(height, width * value), height, radius, Theme.Accent);

		if (hot) painter.FillCircle(x + (width * value), centreY, 6f * scale, Theme.Foreground);
	}
}
