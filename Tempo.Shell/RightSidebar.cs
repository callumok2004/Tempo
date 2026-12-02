using System.Globalization;

using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell;

public sealed class RightSidebar : CardPanel
{
	private const float Padding = 16f;
	private const float RowHeight = 56f;

	private enum Mode : byte
	{
		NowPlaying,
		Queue,
		Recent,
	}

	private enum Target : byte
	{
		Track,
		Tab,
		OpenQueue,
		Close,
	}

	private readonly List<(Target Kind, int Index, string? Uri, float X, float Y, float W, float H)> _targets = [];

	private Mode _mode;
	private NowPlayingInfo? _info;
	private string? _infoFor;
	private CancellationTokenSource? _load;
	private float _scroll;
	private float _content;
	private int _hovered = -1;

	public RightSidebar() : base(string.Empty) { }

	public bool ShowingQueue => _mode != Mode.NowPlaying;

	public void ToggleQueue() {
		_mode = _mode == Mode.NowPlaying ? Mode.Queue : Mode.NowPlaying;
		_scroll = 0f;
		Repaint();
	}

	public void TrackChanged() {
		TrackInfo? track = Player.GetTrack();

		if (track is null || track.Uri == _infoFor) {
			Repaint();
			return;
		}

		_infoFor = track.Uri;
		string artist = track.ArtistUris.FirstOrDefault(uri => uri.Length > 0) ?? string.Empty;

		CancellationTokenSource load = new();
		Interlocked.Exchange(ref _load, load)?.Cancel();

		if (artist.Length == 0) {
			_info = null;
			Repaint();
			return;
		}

		_ = Task.Run(async () => {
			try {
				NowPlayingInfo info = await Catalog.GetNowPlayingAsync(track.Uri, artist, load.Token);

				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_info = info;
					Repaint();
				});
			}
			catch (OperationCanceledException) when (load.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Tempo.Core.Log.Write($"Now playing info failed: {exception.Message}");
			}
		});

		Repaint();
	}

	private int TargetAt(float x, float y) {
		for (int i = _targets.Count - 1; i >= 0; i--) {
			(_, _, _, float tx, float ty, float tw, float th) = _targets[i];

			if (x >= tx && x <= tx + tw && y >= ty && y <= ty + th) return i;
		}

		return -1;
	}

	public override void OnCursorMoved(float x, float y) {
		int target = TargetAt(x, y);
		Cursor = target >= 0 ? CursorCode.Hand : CursorCode.Arrow;

		if (target == _hovered) return;

		_hovered = target;
		Repaint();
	}

	public override void OnCursorExited() {
		_hovered = -1;
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) => button == MouseButton.Left && TargetAt(x, y) >= 0;

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		int index = TargetAt(x, y);

		if (button != MouseButton.Left || index < 0) return false;

		(Target kind, int value, string? uri, _, _, _, _) = _targets[index];

		switch (kind) {
			case Target.Track when uri is not null:
				Playback.Toggle(uri);
				break;
			case Target.Tab:
				_mode = (Mode)value;
				_scroll = 0f;
				break;
			case Target.OpenQueue:
				_mode = Mode.Queue;
				_scroll = 0f;
				break;
			case Target.Close:
				_mode = Mode.NowPlaying;
				_scroll = 0f;
				break;
		}

		Repaint();
		return true;
	}

	public override bool OnMouseWheeled(int delta, float x, float y) {
		float next = Math.Clamp(_scroll - (delta / 120f * 90f * Scale), 0f, MathF.Max(0f, _content - Tall));

		if (next == _scroll) return true;

		_scroll = next;
		_hovered = -1;
		Repaint();
		return true;
	}

	public override void Paint(IPainter painter) {
		_targets.Clear();
		painter.PushClip(ScreenX, ScreenY, Wide, Tall);

		float bottom = _mode == Mode.NowPlaying ? PaintNowPlaying(painter) : PaintQueue(painter);
		_content = bottom + _scroll;

		painter.PopClip();
	}

	private float PaintNowPlaying(IPainter painter) {
		float scale = Scale;
		TrackInfo? track = Player.GetTrack();
		float y = -_scroll;

		if (track is null) {
			Draw.Text(painter, painter.GetUi(14f), "Play something to see it here.", ScreenX + (Padding * scale), ScreenY + (Padding * scale), 24f * scale, Theme.DescriptionForeground);
			return 0f;
		}

		float art = Wide;
		Images.Draw(painter, _info?.HeaderUrl ?? track.CoverUrl, ScreenX, ScreenY + y, art, art, Lucid.Radius * scale, this);
		painter.FillRectangle(ScreenX, ScreenY + y + (art * 0.62f), art, art * 0.38f, new Color(0f, 0f, 0f, 0.45f));

		float textX = ScreenX + (Padding * scale);
		painter.PushClip(textX, ScreenY + y, Wide - (Padding * 2f * scale), art);
		Draw.Text(painter, painter.GetUi(24f, strong: true), track.Name, textX, ScreenY + y + art - (72f * scale), 34f * scale, Theme.Foreground);
		Draw.Text(painter, painter.GetUi(14f), string.Join(", ", track.Artists), textX, ScreenY + y + art - (40f * scale), 22f * scale, Theme.DescriptionForeground);
		painter.PopClip();

		y += art + (12f * scale);

		if (_info is { Credits.Length: > 0 } info) y = PaintCredits(painter, info, y);

		if (_info is { ArtistName.Length: > 0 } about) y = PaintAbout(painter, about, y);

		y = PaintNext(painter, y);
		return y + (12f * scale);
	}

	private float Card(IPainter painter, float y, float height) {
		float scale = Scale;
		painter.FillRoundedRectangle(ScreenX + (8f * scale), ScreenY + y, Wide - (16f * scale), height, Lucid.Radius * scale, Theme.HoverOverlay);
		return y;
	}

	private float PaintCredits(IPainter painter, NowPlayingInfo info, float y) {
		float scale = Scale;
		int count = Math.Min(info.Credits.Length, 4);
		float height = (56f + (count * 50f) + 8f) * scale;
		float left = ScreenX + (24f * scale);

		Card(painter, y, height);
		Draw.Text(painter, painter.GetUi(16f, strong: true), "Credits", left, ScreenY + y + (12f * scale), 32f * scale, Theme.Foreground);

		float row = y + (56f * scale);

		for (int i = 0; i < count; i++) {
			Credit credit = info.Credits[i];
			painter.PushClip(left, ScreenY + row, Wide - (48f * scale), 50f * scale);
			Draw.Text(painter, painter.GetUi(15f), credit.Name, left, ScreenY + row, 24f * scale, Theme.Foreground);
			Draw.Text(painter, painter.GetUi(13f), credit.Role, left, ScreenY + row + (22f * scale), 20f * scale, Theme.DescriptionForeground);
			painter.PopClip();
			row += 50f * scale;
		}

		return y + height + (12f * scale);
	}

	private float PaintAbout(IPainter painter, NowPlayingInfo info, float y) {
		float scale = Scale;
		float left = ScreenX + (24f * scale);
		float textWidth = Wide - (48f * scale);
		ITextFont body = painter.GetUi(13f);
		List<string> lines = Wrap(body, info.Biography, textWidth, 4);
		float avatar = 72f * scale;
		float height = (56f * scale) + avatar + (72f * scale) + (lines.Count * 20f * scale) + (12f * scale);

		Card(painter, y, height);
		Draw.Text(painter, painter.GetUi(16f, strong: true), "About the artist", left, ScreenY + y + (12f * scale), 32f * scale, Theme.Foreground);

		float row = y + (56f * scale);
		Images.Draw(painter, info.AvatarUrl, left, ScreenY + row, avatar, avatar, 4f * scale, this);
		row += avatar + (12f * scale);

		Draw.Text(painter, painter.GetUi(16f, strong: true), info.ArtistName, left, ScreenY + row, 24f * scale, Theme.Foreground);
		row += 26f * scale;

		if (info.MonthlyListeners > 0) Draw.Text(painter, painter.GetUi(14f), $"{info.MonthlyListeners.ToString("N0", CultureInfo.InvariantCulture)} monthly listeners", left, ScreenY + row, 22f * scale, Theme.DescriptionForeground);

		row += 30f * scale;

		foreach (string line in lines) {
			Draw.Text(painter, body, line, left, ScreenY + row, 20f * scale, Theme.DescriptionForeground);
			row += 20f * scale;
		}

		return y + height + (12f * scale);
	}

	private float PaintNext(IPainter painter, float y) {
		float scale = Scale;
		TrackInfo[] upcoming = Player.GetUpcomingTracks();

		if (upcoming.Length == 0) return y;

		float left = ScreenX + (24f * scale);
		float height = (56f + RowHeight + 8f) * scale;

		Card(painter, y, height);
		Draw.Text(painter, painter.GetUi(16f, strong: true), "Next in queue", left, ScreenY + y + (12f * scale), 32f * scale, Theme.Foreground);

		ITextFont link = painter.GetUi(13f, strong: true);
		float linkX = ScreenX + Wide - (24f * scale) - link.Measure("Open queue");
		bool hoverLink = _hovered == _targets.Count;
		Draw.Text(painter, link, "Open queue", linkX, ScreenY + y + (12f * scale), 32f * scale, hoverLink ? Theme.Foreground : Theme.DescriptionForeground);
		_targets.Add((Target.OpenQueue, 0, null, linkX - ScreenX, y + (12f * scale), link.Measure("Open queue"), 32f * scale));

		TrackRow(painter, upcoming[0], y + (52f * scale), false);
		return y + height + (12f * scale);
	}

	private float PaintQueue(IPainter painter) {
		float scale = Scale;
		float y = (8f * scale) - _scroll;
		float x = Padding * scale;
		ITextFont tab = painter.GetUi(16f, strong: true);

		foreach ((string name, Mode mode) in (ReadOnlySpan<(string, Mode)>)[("Queue", Mode.Queue), ("Recently played", Mode.Recent)]) {
			bool selected = _mode == mode;
			bool hover = _hovered == _targets.Count;
			float width = tab.Measure(name);
			Draw.Text(painter, tab, name, ScreenX + x, ScreenY + y, 40f * scale, selected || hover ? Theme.Foreground : Theme.DescriptionForeground);

			if (selected) painter.FillRectangle(ScreenX + x, ScreenY + y + (38f * scale), width, 2f * scale, Theme.Accent);

			_targets.Add((Target.Tab, (int)mode, null, x, y, width, 40f * scale));
			x += width + (20f * scale);
		}

		float close = 32f * scale;
		float closeX = Wide - (Padding * scale) - close;
		bool hoverClose = _hovered == _targets.Count;

		if (hoverClose) painter.FillCircle(ScreenX + closeX + (close / 2f), ScreenY + y + (20f * scale), close / 2f, Theme.HoverOverlay);

		Draw.Icon(painter, "dismiss", ScreenX + closeX + (close / 2f), ScreenY + y + (20f * scale), 16f * scale, Theme.DescriptionForeground);
		_targets.Add((Target.Close, 0, null, closeX, y + (4f * scale), close, close));

		y += 56f * scale;

		if (_mode == Mode.Recent) {
			TrackInfo[] previous = Player.GetPreviousTracks();

			if (previous.Length == 0) Draw.Text(painter, painter.GetUi(13f), "Nothing played yet.", ScreenX + (Padding * scale), ScreenY + y, 24f * scale, Theme.DescriptionForeground);

			foreach (TrackInfo track in previous) {
				TrackRow(painter, track, y, false);
				y += RowHeight * scale;
			}

			return y;
		}

		if (Player.GetTrack() is { } current) {
			Draw.Text(painter, painter.GetUi(16f, strong: true), "Now playing", ScreenX + (Padding * scale), ScreenY + y, 32f * scale, Theme.Foreground);
			y += 36f * scale;
			TrackRow(painter, current, y, true);
			y += (RowHeight + 16f) * scale;
		}

		TrackInfo[] upcoming = Player.GetUpcomingTracks();

		if (upcoming.Length > 0) {
			Draw.Text(painter, painter.GetUi(16f, strong: true), "Next up", ScreenX + (Padding * scale), ScreenY + y, 32f * scale, Theme.Foreground);
			y += 36f * scale;

			foreach (TrackInfo track in upcoming) {
				TrackRow(painter, track, y, false);
				y += RowHeight * scale;
			}
		}

		return y;
	}

	private void TrackRow(IPainter painter, TrackInfo track, float y, bool current) {
		float scale = Scale;
		float height = RowHeight * scale;
		float x = 8f * scale;
		float width = Wide - (16f * scale);
		float image = 40f * scale;
		bool hover = _hovered == _targets.Count;

		if (hover) painter.FillRoundedRectangle(ScreenX + x, ScreenY + y, width, height, 4f * scale, Theme.ListHoverBackground);

		_targets.Add((Target.Track, 0, track.Uri, x, y, width, height));

		float imageX = ScreenX + x + (8f * scale);
		float imageY = ScreenY + y + ((height - image) / 2f);
		Images.Draw(painter, track.CoverUrl, imageX, imageY, image, image, 4f * scale, this);

		if (hover) {
			painter.FillRoundedRectangle(imageX, imageY, image, image, 4f * scale, new Color(0f, 0f, 0f, 0.5f));
			Draw.Icon(painter, current && Player.GetState() == PlaybackState.Playing ? "pause" : "play", imageX + (image / 2f), imageY + (image / 2f), 16f * scale, Theme.Foreground);
		}

		float textX = imageX + image + (12f * scale);
		painter.PushClip(textX, ScreenY + y, ScreenX + x + width - textX - (8f * scale), height);
		Draw.Text(painter, painter.GetUi(15f), track.Name, textX, ScreenY + y + (8f * scale), 22f * scale, current ? Theme.Accent : Theme.Foreground);
		Draw.Text(painter, painter.GetUi(13f), string.Join(", ", track.Artists), textX, ScreenY + y + (29f * scale), 20f * scale, Theme.DescriptionForeground);
		painter.PopClip();
	}

	private static List<string> Wrap(ITextFont font, string text, float width, int maxLines) {
		List<string> lines = [];
		string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
		string line = string.Empty;

		foreach (string word in words) {
			string candidate = line.Length == 0 ? word : $"{line} {word}";

			if (font.Measure(candidate) <= width) {
				line = candidate;
				continue;
			}

			lines.Add(line);
			line = word;

			if (lines.Count == maxLines) break;
		}

		if (lines.Count < maxLines && line.Length > 0) lines.Add(line);

		if (lines.Count == maxLines && words.Length > 0) {
			string last = lines[^1];

			while (last.Length > 0 && font.Measure(last + "…") > width) last = last[..^1];

			lines[^1] = last.TrimEnd() + "…";
		}

		return lines;
	}
}
