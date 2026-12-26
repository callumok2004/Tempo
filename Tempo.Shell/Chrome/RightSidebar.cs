using System.Globalization;

using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Chrome;

public sealed class RightSidebar : ScrollPage
{
	private const float Padding = 16f;
	private const float RowHeight = 56f;

	private enum Mode : byte
	{
		NowPlaying,
		Queue,
		Recent,
	}

	private Mode _mode;
	private NowPlayingInfo? _info;
	private string _listeners = string.Empty;
	private string? _infoFor;
	private CancellationTokenSource? _load;
	private int _selected = -1;
	private readonly TextWrap _biography = new();

	private readonly PageKit _kit;
	private readonly ControlPool<LinkButton> _tabs;
	private readonly GlyphButton _close;
	private readonly ControlPool<LinkButton> _headers;
	private readonly ControlPool<LinkButton> _from;
	private readonly List<(string Uid, float Top, float Bottom)> _slots = [];
	private int _drop = -1;
	private bool _dropAfter;
	private readonly Action<TrackRow, float> _dragMoved;
	private readonly Action<string> _dropped;
	private readonly Action _showQueue;
	private readonly Action _showRecent;
	private TrackInfo[]? _recentFor;
	private TrackItem[] _recent = [];
	private TrackInfo? _currentFor;
	private TrackItem[] _current = [];
	private QueueItem[]? _queueFor;
	private QueueItem[] _queued = [];
	private QueueItem[] _next = [];
	private TrackItem[] _queuedRows = [];
	private TrackItem[] _nextRows = [];

	public RightSidebar() {
		_mode = Enum.TryParse(Layout.GetText("right.mode"), out Mode mode) ? mode : Mode.NowPlaying;
		_dragMoved = (_, screenY) => DragMoved(screenY);
		_dropped = Drop;
		_showQueue = () => SetMode(Mode.Queue);
		_showRecent = () => SetMode(Mode.Recent);
		_kit = new PageKit(this, static entity => Navigator.Open?.Invoke(entity.Uri));
		_tabs = new ControlPool<LinkButton>(this, static () => new LinkButton { FontSize = 16f, Underline = false });
		_headers = new ControlPool<LinkButton>(this, static () => new LinkButton { FontSize = 14f, Underline = false });
		_from = new ControlPool<LinkButton>(this, static () => new LinkButton { FontSize = 16f });
		_close = new GlyphButton("dismiss", 16f, () => SetMode(Mode.NowPlaying)) { Tip = "Close" };
		AddChild(_close);
	}

	protected override float WheelStep => 90f;

	private void SetMode(Mode mode) {
		_mode = mode;
		_selected = -1;
		Layout.SetText("right.mode", _mode.ToString());
		ScrollToTop();
	}

	public bool ShowingQueue => _mode != Mode.NowPlaying;

	public void ToggleQueue() {
		SetMode(_mode == Mode.NowPlaying ? Mode.Queue : Mode.NowPlaying);
	}

	private int _signature = -1;

	private static int Signature(TrackInfo? track) {
		HashCode hash = new();
		hash.Add(track?.Uri);

		foreach (TrackInfo previous in Player.GetPreviousTracks()) hash.Add(previous.Uri);

		hash.Add('|');

		foreach (QueueItem upcoming in Player.GetQueue()) {
			hash.Add(upcoming.Uid);
			hash.Add(upcoming.Track.Uri);
			hash.Add(upcoming.Source);
			hash.Add(upcoming.QueuedBy);
		}

		hash.Add(Player.GetContextDescription());
		hash.Add(Player.IsAutoplaying());
		hash.Add(Player.IsDj());
		return hash.ToHashCode();
	}

	public void TrackChanged() {
		TrackInfo? track = Player.GetTrack();
		int signature = Signature(track);

		if (signature == _signature) {
			Repaint();
			return;
		}

		_signature = signature;

		if (track is null || track.Uri == _infoFor) {
			Refresh();
			return;
		}

		_infoFor = track.Uri;
		string artist = track.ArtistUris.FirstOrDefault(uri => uri.Length > 0) ?? string.Empty;

		CancellationTokenSource load = new();
		Interlocked.Exchange(ref _load, load)?.Cancel();
		_info = _info?.ArtistUri == artist ? _info with { Credits = [] } : null;

		if (artist.Length == 0) {
			Refresh();
			return;
		}

		_ = Task.Run(async () => {
			try {
				NowPlayingInfo info = await Catalog.GetNowPlayingAsync(track.Uri, artist, load.Token);

				Host.Post(() => {
					if (load.IsCancellationRequested) return;

					_info = info;
					_listeners = $"{info.MonthlyListeners.ToString("N0", CultureInfo.InvariantCulture)} monthly listeners";
					Refresh();
				});
			}
			catch (OperationCanceledException) when (load.IsCancellationRequested) {
			}
			catch (Exception exception) {
				Tempo.Core.Log.Write($"Now playing info failed: {exception.Message}");
			}
		});

		Refresh();
	}

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		_kit.Begin();
		_tabs.Begin();
		_headers.Begin();
		_from.Begin();
		_slots.Clear();
		float bottom = _mode == Mode.NowPlaying ? PaintNowPlaying(painter, top) : PaintQueue(painter, top);
		_close.Visible = _mode != Mode.NowPlaying;
		_from.End();
		_headers.End();
		_tabs.End();
		_kit.End();
		return bottom;
	}

	private float PaintNowPlaying(Canvas painter, float top) {
		float scale = Scale;
		TrackInfo? track = Player.GetTrack();
		float y = top;

		if (track is null) {
			painter.Text(painter.GetUi(14f), "Play something to see it here.", (Padding * scale), (Padding * scale), 24f * scale, Theme.DescriptionForeground);
			return 0f;
		}

		float art = Wide;
		painter.Image(_info?.HeaderUrl ?? track.CoverUrl, 0f, y, art, art, Lucid.Radius * scale);
		painter.FillRectangle(0f, y + (art * 0.62f), art, art * 0.38f, new Color(0f, 0f, 0f, 0.45f));

		float textX = (Padding * scale);
		painter.PushClip(textX, y, Wide - (Padding * 2f * scale), art);
		painter.Text(painter.GetUi(24f, strong: true), track.Name, textX, y + art - (72f * scale), 34f * scale, Theme.Foreground);
		painter.Text(painter.GetUi(14f), Current(track)[0].Artists, textX, y + art - (40f * scale), 22f * scale, Theme.DescriptionForeground);
		painter.PopClip();

		y += art + (12f * scale);

		if (_info is { Credits.Length: > 0 } info) y = PaintCredits(painter, info, y);

		if (_info is { ArtistName.Length: > 0 } about) y = PaintAbout(painter, about, y);

		return y + (12f * scale);
	}

	private float Card(Canvas painter, float y, float height) {
		float scale = Scale;
		painter.FillRoundedRectangle((8f * scale), y, Wide - (16f * scale), height, Lucid.Radius * scale, Theme.HoverOverlay);
		return y;
	}

	private float PaintCredits(Canvas painter, NowPlayingInfo info, float y) {
		float scale = Scale;
		int count = Math.Min(info.Credits.Length, 4);
		float height = (56f + (count * 50f) + 8f) * scale;
		float left = (24f * scale);

		Card(painter, y, height);
		painter.Text(painter.GetUi(16f, strong: true), "Credits", left, y + (12f * scale), 32f * scale, Theme.Foreground);

		float row = y + (56f * scale);

		for (int i = 0; i < count; i++) {
			Credit credit = info.Credits[i];
			painter.PushClip(left, row, Wide - (48f * scale), 50f * scale);
			painter.Text(painter.GetUi(15f), credit.Name, left, row, 24f * scale, Theme.Foreground);
			painter.Text(painter.GetUi(13f), credit.Role, left, row + (22f * scale), 20f * scale, Theme.DescriptionForeground);
			painter.PopClip();
			row += 50f * scale;
		}

		return y + height + (12f * scale);
	}

	private float PaintAbout(Canvas painter, NowPlayingInfo info, float y) {
		float scale = Scale;
		float left = (24f * scale);
		float textWidth = Wide - (48f * scale);
		ITextFont body = painter.GetUi(13f);
		ReadOnlySpan<ReadOnlyMemory<char>> lines = _biography.Lines(body, info.Biography, textWidth, 4);
		float avatar = 72f * scale;
		float height = (56f * scale) + avatar + (72f * scale) + (lines.Length * 20f * scale) + (12f * scale);

		Card(painter, y, height);
		painter.Text(painter.GetUi(16f, strong: true), "About the artist", left, y + (12f * scale), 32f * scale, Theme.Foreground);

		float row = y + (56f * scale);
		painter.Image(info.AvatarUrl, left, row, avatar, avatar, 4f * scale);
		row += avatar + (12f * scale);

		painter.Text(painter.GetUi(16f, strong: true), info.ArtistName, left, row, 24f * scale, Theme.Foreground);
		row += 26f * scale;

		if (info.MonthlyListeners > 0) painter.Text(painter.GetUi(14f), _listeners, left, row, 22f * scale, Theme.DescriptionForeground);

		row += 30f * scale;

		foreach (ReadOnlyMemory<char> line in lines) {
			painter.Text(body, line, left, row, 20f * scale, Theme.DescriptionForeground);
			row += 20f * scale;
		}

		return y + height + (12f * scale);
	}

	private float PaintQueue(Canvas painter, float top) {
		float scale = Scale;
		float y = top + (8f * scale);
		float x = Padding * scale;
		float tabHeight = 40f * scale;

		foreach ((string name, Mode mode) in (ReadOnlySpan<(string, Mode)>)[("Queue", Mode.Queue), ("Recently played", Mode.Recent)]) {
			bool selected = _mode == mode;
			LinkButton tab = _tabs.Take();
			tab.SetText(name);
			tab.Foreground = selected ? Theme.Foreground : Theme.DescriptionForeground;
			tab.Action = mode == Mode.Queue ? _showQueue : _showRecent;
			float width = tab.Place(x, y, tabHeight);

			if (selected) painter.FillRectangle(x, y + (38f * scale), width, 2f * scale, Theme.Accent);

			x += width + (20f * scale);
		}

		float close = 32f * scale;
		_close.SetBounds(Wide - (Padding * scale) - close, y + (4f * scale), close, close);
		y += 56f * scale;

		float left = Padding * scale;
		float width2 = Wide - (Padding * 2f * scale);

		if (_mode == Mode.Recent) {
			TrackInfo[] previous = Player.GetPreviousTracks();

			if (previous.Length == 0) painter.Text(painter.GetUi(13f), "Nothing played yet.", left, y, 24f * scale, Theme.DescriptionForeground);

			if (_recentFor != previous) {
				_recentFor = previous;
				_recent = Array.ConvertAll(previous, static track => Item(track));
			}

			return Rows(_recent, y, left, width2, 0);
		}

		if (Player.IsDj() && Player.GetContextDescription() is { } station) {
			painter.Text(painter.GetUi(13f), station, left, y, 24f * scale, Theme.DescriptionForeground);
			y += 32f * scale;
		}

		if (Player.GetTrack() is { } current) {
			painter.Text(painter.GetUi(16f, strong: true), "Now playing", left, y, 32f * scale, Theme.Foreground);
			y = Rows(Current(current), y + (36f * scale), left, width2, -1) + (16f * scale);
		}

		QueueItem[] all = Player.GetQueue();

		if (_queueFor != all) {
			_queueFor = all;
			_queued = Array.FindAll(all, static item => item.Source == QueueSource.Queue);
			_next = Array.FindAll(all, static item => item.Source != QueueSource.Queue);
			_queuedRows = Array.ConvertAll(_queued, static item => Item(item.Track));
			_nextRows = Array.ConvertAll(_next, static item => Item(item.Track));
		}

		QueueItem[] queued = _queued;
		QueueItem[] next = _next;
		ITextFont heading = painter.GetUi(16f, strong: true);

		if (queued.Length > 0) {
			painter.Text(heading, "Next in queue", left, y, 32f * scale, Theme.Foreground);
			LinkButton clear = _headers.Take();
			clear.SetText("Clear queue");
			clear.Foreground = Theme.DescriptionForeground;
			clear.Action = static () => ConfirmDialog.Show("Clear queue?", "You can't undo this.", "Clear", static () => Player.ClearQueue());
			float clearWidth = clear.Measure();
			clear.Place(left + width2 - clearWidth, y, 32f * scale);
			y = Rows(_queuedRows, y + (36f * scale), left, width2, 0, queued) + (16f * scale);
		}

		if (next.Length > 0) {
			string? context = Player.GetContextUri();
			string? description = Player.GetContextDescription() ?? ContextName(context);

			if (description is not null && context is not null && !Player.IsAutoplaying() && next[0].Source != QueueSource.Autoplay) {
				const string prefix = "Next from: ";
				painter.Text(heading, prefix, left, y, 32f * scale, Theme.Foreground);
				LinkButton from = _from.Take();
				from.SetText(description);
				from.Foreground = Theme.Foreground;
				from.Action = () => Navigator.Open?.Invoke(context);
				from.Place(left + heading.Measure(prefix), y, 32f * scale);
			}
			else painter.Text(heading, "Next up", left, y, 32f * scale, Theme.Foreground);

			y = Rows(_nextRows, y + (36f * scale), left, width2, queued.Length, next);
		}

		return y;
	}

	private static void Activate(string uri, QueueItem? item) {
		if (item is { Uid.Length: > 0 }) Player.SkipTo(item.Uid, item.Track.Uri);
		else Playback.Toggle(uri);
	}

	private static TrackItem Item(TrackInfo track) => new(track.Uri, track.Name, track.CoverUrl, track.Artists, track.ArtistUris, string.Join(", ", track.Artists), null, track.AlbumUri, null, track.Duration, true, false, 0);

	private TrackItem[] Current(TrackInfo track) {
		if (ReferenceEquals(track, _currentFor)) return _current;

		_currentFor = track;
		return _current = [Item(track)];
	}

	private static JamMember? MemberOf(JamMember[] members, string? user) {
		if (user is null) return null;

		foreach (JamMember member in members)
			if (member.Username == user) return member;

		return null;
	}

	private float Rows(TrackItem[] items, float y, float left, float width, int offset, QueueItem[]? queue = null) {
		JamMember[] members = queue is null ? [] : Connect.Jam.Session?.Members ?? [];

		if (queue is not null) {
			float row = TrackRow.Height * Scale;

			for (int i = 0; i < queue.Length; i++) _slots.Add((queue[i].Uid, y + (i * row) + Scroll, y + ((i + 1) * row) + Scroll));
		}

		return _kit.Tracks(items, y, index => Activate(items[index].Uri, queue is null ? null : queue[index]), offset >= 0 ? _selected - offset : -1, index => {
			_selected = index + offset;
			Refresh();
		}, left: left, width: width, numbers: false, durations: false, configure: queue is null ? null : (index, row) => {
			QueueItem item = queue[index];

			if (item.Uid.Length == 0) return;

			row.Uid = item.Uid;
			row.QueuedBy = MemberOf(members, item.QueuedBy);
			row.Remove = static uid => Player.RemoveFromQueue(uid);
			row.DragMoved = _dragMoved;
			row.Dropped = _dropped;
		});
	}

	private string? _nameFor;
	private string? _name;

	private string? ContextName(string? context) {
		if (context is null) return null;

		if (context.StartsWith("spotify:artist:", StringComparison.Ordinal)) return Player.GetTrack() is { } track && Array.IndexOf(track.ArtistUris, context) is var artist and >= 0 && artist < track.Artists.Length ? track.Artists[artist] : null;

		if (!context.Contains(":playlist:", StringComparison.Ordinal) && !context.StartsWith("spotify:album:", StringComparison.Ordinal) && !context.Contains(":collection", StringComparison.Ordinal)) return null;

		if (context == _nameFor) return _name;

		_nameFor = context;
		_name = null;

		_ = Task.Run(async () => {
			try {
				Collection collection = await Catalog.GetCollectionAsync(context, 0, 1, CancellationToken.None);

				Host.Post(() => {
					if (_nameFor != context || collection.Name.Length == 0) return;

					_name = collection.Name;
					_signature = -1;
					Refresh();
				});
			}
			catch (Exception exception) {
				Tempo.Core.Log.Write($"Queue context name failed: {exception.Message}");
			}
		});

		return null;
	}

	private void DragMoved(float screenY) {
		float row = TrackRow.Height * Scale;
		float local = screenY - ScreenY;

		if (local < row / 2f) Scroll = MathF.Max(0f, Scroll - (row / 4f));
		else if (local > Tall - (row / 2f)) Scroll += row / 4f;

		float content = local + Scroll;
		int index = _slots.FindIndex(slot => content >= slot.Top && content < slot.Bottom);
		bool after = index >= 0 && content - _slots[index].Top >= (_slots[index].Bottom - _slots[index].Top) / 2f;

		if (index == _drop && after == _dropAfter) return;

		_drop = index;
		_dropAfter = after;
		Repaint();
	}

	private void Drop(string uid) {
		int index = _drop;
		bool after = _dropAfter;
		_drop = -1;
		Repaint();

		if ((uint)index >= (uint)_slots.Count || _slots[index].Uid == uid) return;

		Player.MoveInQueue(uid, _slots[index].Uid, after);
	}

	public override void PostChildPaint(IPainter painter) {
		base.PostChildPaint(painter);

		if ((uint)_drop >= (uint)_slots.Count) return;

		float scale = Scale;
		(string _, float top, float bottom) = _slots[_drop];
		float y = ScreenY - Scroll + (_dropAfter ? bottom : top);
		painter.PushClip(ScreenX, ScreenY, Wide, Tall);
		painter.FillRoundedRectangle(ScreenX + (8f * scale), y - scale, Wide - (16f * scale), 2f * scale, scale, Theme.Accent);
		painter.PopClip();
	}
}
