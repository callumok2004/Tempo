using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Pages;

public sealed class LyricsView : ScrollPage
{
	private const float LineHeight = 48f;
	private const float Padding = 48f;
	private const int TickMs = 100;
	private const long FollowDelayMs = 5_000;

	private readonly ControlPool<LyricRow> _lines;

	private Lyrics? _lyrics;
	private string? _loadedFor;
	private string? _status;
	private CancellationTokenSource? _load;
	private int _active = -1;
	private bool _follow = true;
	private bool _holdScroll;
	private long _scrolledAt;

	public LyricsView() => _lines = new ControlPool<LyricRow>(this, () => new LyricRow { Seek = Seek });

	protected override float WheelStep => LineHeight * 2f;

	public void TrackChanged() {
		if (!Visible) return;

		TrackInfo? track = Player.GetTrack();
		string? uri = track?.Uri;

		if (uri == _loadedFor) return;

		_loadedFor = uri;
		_lyrics = null;
		_active = -1;
		_follow = true;
		_status = uri is null ? "Nothing playing" : "Loading lyrics...";
		ScrollToTop();

		CancellationTokenSource load = new();
		Interlocked.Exchange(ref _load, load)?.Cancel();

		if (track is null) return;

		_ = Task.Run(async () => {
			try {
				Lyrics? lyrics = await Content.GetLyricsAsync(track, load.Token);

				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_lyrics = lyrics is { Lines.Length: > 0 } ? lyrics : null;
					_status = _lyrics is null ? "Looks like we don't have lyrics for this song." : null;
					Refresh();
				});
			}
			catch (OperationCanceledException) when (load.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_loadedFor = null;
					_status = $"Couldn't load lyrics: {exception.Message}";
					Refresh();
				});
			}
		});
	}

	public void Activate() {
		TrackChanged();
		AddTickSignal(TickMs);
	}

	public override void OnTick() {
		if (!Visible) {
			RemoveTickSignal();
			return;
		}

		if (_lyrics is not { Synced: true } lyrics) return;

		TimeSpan position = Player.GetPosition();
		int active = -1;

		for (int i = 0; i < lyrics.Lines.Length; i++) {
			if (lyrics.Lines[i].Start > position) break;

			active = i;
		}

		if (active == _active) return;

		_active = active;

		if (!_follow && !Bar.Dragging && Environment.TickCount64 - _scrolledAt >= FollowDelayMs) _follow = true;

		if (_holdScroll) _holdScroll = false;
		else if (_follow) Scroll = MathF.Max(0f, (active * LineHeight * Scale) - (Tall * 0.35f));

		Refresh();
	}

	private void Seek(TimeSpan start) {
		Player.Seek(start);
		_holdScroll = true;
	}

	public override bool OnMouseWheeled(int delta, float x, float y) {
		_follow = false;
		_scrolledAt = Environment.TickCount64;
		return base.OnMouseWheeled(delta, x, y);
	}

	public override void OnCursorMoved(float x, float y) {
		if (Bar.Dragging) {
			_follow = false;
			_scrolledAt = Environment.TickCount64;
		}

		base.OnCursorMoved(x, y);
	}

	public override void PaintBackground(IPainter painter) {
		base.PaintBackground(painter);
		painter.FillRectangle(ScreenX, ScreenY, Wide, Tall, Theme.Accent.WithAlpha(0.18f));
	}

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		float scale = Scale;
		float left = Padding * scale;
		_lines.Begin();

		if (_lyrics is not { } lyrics) {
			painter.Text(painter.GetUi(24f, strong: true), _status ?? string.Empty, left, top + left, 40f * scale, Theme.Foreground);
			_lines.End();
			return 0f;
		}

		float line = LineHeight * scale;
		float start = top + left;

		for (int i = 0; i < lyrics.Lines.Length; i++) {
			float y = start + (i * line);

			if (y + line < 0f || y > Tall) continue;

			LyricRow control = _lines.Take();
			control.Bind(lyrics.Lines[i], lyrics.Synced, !lyrics.Synced || i == _active ? 1f : i < _active ? 0.7f : 0.45f);
			control.SetBounds(left, y, Wide - (left * 2f), line);
		}

		_lines.End();

		float end = start + (lyrics.Lines.Length * line);

		if (lyrics.Provider.Length > 0) painter.Text(painter.GetUi(12f), $"Lyrics provided by {lyrics.Provider}", left, end + (16f * scale), 20f * scale, Theme.DescriptionForeground);

		return end + left;
	}

	private sealed class LyricRow : Panel
	{
		private LyricLine? _line;
		private bool _synced;
		private float _alpha;

		public Action<TimeSpan>? Seek { get; set; }

		public void Bind(LyricLine line, bool synced, float alpha) {
			_line = line;
			_synced = synced;
			_alpha = alpha;
			Cursor = synced ? CursorCode.Hand : CursorCode.Arrow;
		}

		public override void OnCursorEntered() => Repaint();

		public override void OnCursorExited() => Repaint();

		public override bool OnMousePressed(MouseButton button, float x, float y) {
			if (button != MouseButton.Left || !_synced || _line is not { } line) return false;

			Seek?.Invoke(line.Start);
			return true;
		}

		public override void Paint(IPainter painter) {
			if (_line is not { } line) return;

			float alpha = _synced && IsCursorOver && _alpha < 1f ? 0.85f : _alpha;
			Draw.Text(painter, painter.GetUi(28f, strong: true), line.Words.Length == 0 ? "♪" : line.Words, ScreenX, ScreenY, Tall, Theme.Foreground.WithAlpha(alpha));
		}
	}
}
