using System.Globalization;

using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public sealed record TrackItem(string Uri, string Name, string? ImageUrl, string[] ArtistNames, string[] ArtistUris, string Artists, string? Album, string? AlbumUri, string? Extra, TimeSpan Duration, bool Playable, bool Explicit, int Number);

public sealed class TrackRow : Panel
{
	public const float Height = 56f;

	private readonly Links _links;

	public TrackRow() {
		_links = new Links(this);
		Cursor = CursorCode.Arrow;
	}

	public TrackItem? Item { get; private set; }

	public int Index { get; private set; }

	public bool Selected { get; set; }

	public bool ShowArt { get; set; } = true;

	public bool ShowNumber { get; set; } = true;

	public bool ShowDuration { get; set; } = true;

	public float AlbumX { get; set; } = -1f;

	public float ExtraX { get; set; } = -1f;

	public Action<int>? Play { get; set; }

	public Action<int>? Select { get; set; }

	public string? Uid { get; set; }

	public JamMember? QueuedBy {
		get;
		set {
			if (ReferenceEquals(field, value)) return;

			field = value;
			_queuedTip = null;
		}
	}

	public Action<string>? Remove { get; set; }

	public Action<TrackRow, float>? DragMoved { get; set; }

	public Action<string>? Dropped { get; set; }

	private string? _queuedTip;
	private bool _pressed;
	private bool _dragging;
	private float _pressY;

	private bool OverQueuedBy(float x, float y) => QueuedBy is not null && x >= Wide - Inset - (32f * Scale) && MathF.Abs(y - (Tall / 2f)) <= 12f * Scale;

	public void Bind(TrackItem item, int index) {
		if (!ReferenceEquals(item, Item)) _links.Exit();

		Item = item;
		Index = index;
		Track();
	}

	private float Inset => 8f * Scale;

	private bool OverNumber(float x) => x < Inset + ((ShowNumber ? 32f : 40f) * Scale);

	public override void OnCursorEntered() => Repaint();

	public override void OnCursorExited() {
		_links.Exit();
		Tooltip.Leave(this);
		Repaint();
	}

	public override void OnCursorMoved(float x, float y) {
		if (_pressed && Item is { } item && DragMoved is { } moved) {
			if (!_dragging && MathF.Abs(y - _pressY) >= 6f * Scale) {
				_dragging = true;
				Cursor = CursorCode.SizeNorthSouth;
			}

			if (_dragging) {
				moved(this, ScreenY + y);
				return;
			}
		}

		_links.Hover(x, y);
		Cursor = _links.IsHovering || OverNumber(x) ? CursorCode.Hand : CursorCode.Arrow;

		if (QueuedBy is { } member && OverQueuedBy(x, y)) Tooltip.Hover(this, _queuedTip ??= $"Queued by {member.Name}");
		else Tooltip.Leave(this);
	}

	private void TogglePlay() {
		if (IsCurrent && Player.GetState() is PlaybackState.Playing or PlaybackState.Paused) Player.TogglePause();
		else Play?.Invoke(Index);
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (Item is not { } item) return false;

		if (button == MouseButton.Right) {
			Select?.Invoke(Index);
			Action<string>? remove = Remove;
			string? uid = Uid;
			ContextMenus.Track(this, x, y, item.Uri, item.ArtistNames, item.ArtistUris, item.AlbumUri, remove is null || uid is null ? null : () => remove(uid));
			return true;
		}

		if (button != MouseButton.Left) return false;

		if (_links.Press(x, y)) return true;

		if (OverQueuedBy(x, y) && QueuedBy is { } member) {
			Navigator.Open?.Invoke($"spotify:user:{member.Username}");
			return true;
		}

		if (OverNumber(x)) TogglePlay();
		else Select?.Invoke(Index);

		if (DragMoved is null) return true;

		_pressed = true;
		_pressY = y;
		Ui?.SetMouseCapture(this);
		return true;
	}

	public override bool OnMouseDoublePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return OnMousePressed(button, x, y);

		if (OverNumber(x)) return true;

		if (!_links.Press(x, y)) Play?.Invoke(Index);

		return true;
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (_pressed) {
			bool dragged = _dragging;
			_pressed = false;
			_dragging = false;
			Cursor = CursorCode.Arrow;
			Ui?.SetMouseCapture(null);

			if (dragged) {
				if (Uid is { } uid) Dropped?.Invoke(uid);

				return true;
			}
		}

		_links.Release(x, y);
		return true;
	}

	public override void Paint(IPainter painter) {
		if (Item is not { } track) return;

		Track();

		float scale = Scale;
		float row = Tall;
		float number = ScreenX + Inset;
		float y = ScreenY;
		string? playingUri = Player.GetTrack()?.Uri;
		bool current = track.Uri == playingUri;
		bool isPlaying = current && Player.GetState() == PlaybackState.Playing;

		bool hover = IsCursorOver;
		Color unplayable = Theme.Foreground.WithAlpha(0.6f);
		Color dim = track.Playable ? Theme.DescriptionForeground : unplayable;
		ITextFont name = painter.GetUi(15f);
		ITextFont body = painter.GetUi(13f);
		float right = ScreenX + Wide - Inset;

		_links.Clear();

		if (Selected || hover) painter.FillRoundedRectangle(ScreenX, y + scale, Wide, row - (2f * scale), 8f * scale, Selected ? Theme.ListActiveSelectionBackground : Theme.ListHoverBackground);

		float textX = number;

		if (ShowNumber) {
			if (hover) Draw.Icon(painter, isPlaying ? "pause" : "play", number + (16f * scale), y + (row / 2f), 14f * scale, Theme.Foreground);
			else if (isPlaying) Equalizer(painter, number + (16f * scale), y + (row / 2f), scale, true);
			else {
				Span<char> buffer = stackalloc char[11];
				track.Number.TryFormat(buffer, out int written, provider: CultureInfo.InvariantCulture);
				ReadOnlySpan<char> index = buffer[..written];
				Draw.Text(painter, body, index, number + (16f * scale) - (body.Measure(index) / 2f), y, row, current ? Theme.Accent : dim);
			}

			textX += 40f * scale;
		}

		if (ShowArt) {
			float cover = 40f * scale;
			float coverY = y + ((row - cover) / 2f);
			Images.Draw(painter, track.ImageUrl, textX, coverY, cover, cover, 4f * scale, this);

			if (!ShowNumber && hover) {
				painter.FillRoundedRectangle(textX, coverY, cover, cover, 4f * scale, new Color(0f, 0f, 0f, 0.5f));
				Draw.Icon(painter, isPlaying ? "pause" : "play", textX + (cover / 2f), coverY + (cover / 2f), cover * 0.42f, Theme.Foreground);
			}

			textX += cover + (12f * scale);
		}

		float albumX = AlbumX >= 0f ? ScreenX + AlbumX : -1f;
		float extraX = ExtraX >= 0f ? ScreenX + ExtraX : -1f;
		if (QueuedBy is { } member) {
			float avatar = 24f * scale;
			right -= avatar;
			Images.Draw(painter, member.ImageUrl, right, y + ((row - avatar) / 2f), avatar, avatar, avatar / 2f, this);
			right -= 8f * scale;
		}

		float textRight = (albumX >= 0f ? albumX : extraX >= 0f ? extraX : ShowDuration ? right - (64f * scale) : right) - (16f * scale);
		bool subtitle = track.ArtistNames.Length > 0 || track.Artists.Length > 0;
		Color title = current ? Theme.Accent : track.Playable ? Theme.Foreground : unplayable;

		painter.PushClip(textX, y, MathF.Max(0f, textRight - textX), row);

		float nameX = textX;

		if (track.Explicit && !subtitle) {
			Badge(painter, textX, y + (32f * scale), scale);
			_links.Draw(painter, name, track.Name, track.Uri, textX, y + (8f * scale), 22f * scale, title);
		}
		else if (subtitle) {
			_links.Draw(painter, name, track.Name, track.Uri, textX, y + (8f * scale), 22f * scale, title);

			if (track.Explicit) {
				Badge(painter, textX, y + (32f * scale), scale);
				nameX += 22f * scale;
			}

			_links.DrawList(painter, body, track.ArtistNames, track.ArtistUris, track.Artists, nameX, y + (29f * scale), 20f * scale, dim);
		}
		else _links.Draw(painter, name, track.Name, track.Uri, textX, y, row, title);

		painter.PopClip();

		if (albumX >= 0f && track.Album is { Length: > 0 } album) {
			float albumRight = (extraX >= 0f ? extraX : right - (64f * scale)) - (16f * scale);
			painter.PushClip(albumX, y, MathF.Max(0f, albumRight - albumX), row);
			_links.Draw(painter, body, album, track.AlbumUri, albumX, y, row, dim);
			painter.PopClip();
		}

		if (extraX >= 0f && track.Extra is { Length: > 0 } extra) Draw.Text(painter, body, extra, extraX, y, row, dim);

		if (!ShowDuration) return;

		ReadOnlySpan<char> length = MainView.Format(track.Duration, stackalloc char[16]);
		Draw.Text(painter, body, length, right - body.Measure(length) - (16f * scale), y, row, dim);
	}

	private static void Badge(IPainter painter, float x, float y, float scale) {
		float badge = 16f * scale;
		painter.FillRoundedRectangle(x, y, badge, badge, 2f * scale, Theme.DescriptionForeground);
		Draw.Text(painter, painter.GetUi(10f, strong: true), "E", x + (4.5f * scale), y, badge, Theme.WindowBackground);
	}

	private bool _ticking;

	private bool IsCurrent => Item is { } item && item.Uri == Player.GetTrack()?.Uri;

	private bool Animates => ShowNumber && IsCurrent && Player.GetState() == PlaybackState.Playing;

	public override void OnTick() {
		if (!IsShowing || !Animates) {
			_ticking = false;
			RemoveTickSignal();
		}

		RepaintIcon();
	}

	private void RepaintIcon() => Repaint(Inset, 0f, 32f * Scale, Tall);

	private void Track() {
		if (_ticking || !Animates) return;

		_ticking = true;
		AddTickSignal(50);
	}

	public static void Equalizer(IPainter painter, float centreX, float centreY, float scale, bool animated) {
		float bar = 3f * scale;
		float gap = 2f * scale;
		float left = centreX - (((bar * 3f) + (gap * 2f)) / 2f);
		float bottom = centreY + (7f * scale);
		double time = Environment.TickCount64 / 1000d;

		foreach ((int index, float rest, double speed, double phase) in (ReadOnlySpan<(int, float, double, double)>)[(0, 8f, 7.1, 0.0), (1, 12f, 5.3, 1.7), (2, 6f, 6.4, 3.1)]) {
			float height = animated ? 3f + (11f * (float)((Math.Sin((time * speed) + phase) + 1d) / 2d)) : rest;
			painter.FillRoundedRectangle(left + (index * (bar + gap)), bottom - (height * scale), bar, height * scale, scale, Theme.Accent);
		}
	}
}
