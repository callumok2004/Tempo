using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Pages;

public sealed class JamPage : ScrollPage
{
	private const float Padding = 32f;
	private const float RowHeight = 56f;
	private const float MemberHeight = 56f;
	private const float SectionGap = 32f;
	private const float ButtonHeight = 32f;

	private readonly List<PillButton> _buttons = [];
	private int _used;
	private string? _status;
	private bool _busy;

	private readonly TextEntry _join = new() {
		Pill = true,
		FontSize = 13f,
		Placeholder = "Paste a Jam invite link and press Enter",
	};

	private readonly Switch _queueOnly = new();
	private readonly Switch _volumeControl = new();

	public JamPage() {
		AddChild(_join);
		AddChild(_queueOnly);
		AddChild(_volumeControl);

		_join.Submitted = () => {
			string link = _join.GetString().Trim();

			if (link.Length == 0) return;

			_join.SetText(string.Empty);
			Run("Joining Jam...", cancellation => Connect.JoinJamAsync(link, cancellation), "Couldn't join that Jam. Check the link is current.");
		};
		_queueOnly.Changed = on => Run("Updating...", cancellation => Connect.SetJamQueueOnlyAsync(on, cancellation), "Couldn't change that setting.");
		_volumeControl.Changed = on => Run("Updating...", cancellation => Connect.SetJamVolumeControlAsync(on, cancellation), "Couldn't change that setting.");
		Connect.OnJamChanged(() => Host.Post(Refresh));
	}

	public void Activate() {
		_status = null;
		_ = Connect.RefreshJamAsync(CancellationToken.None);
		ScrollToTop();
	}

	private void Run(string pending, Func<CancellationToken, Task<bool>> action, string failure) {
		if (_busy) return;

		_busy = true;
		_status = pending;
		Refresh();

		_ = Task.Run(async () => {
			bool ok = false;

			try {
				ok = await action(CancellationToken.None);
			}
			catch (Exception exception) {
				Tempo.Core.Log.Write($"Jam action failed: {exception.Message}");
			}

			Host.Post(() => {
				_busy = false;
				_status = ok ? null : failure;
				Refresh();
			});
		});
	}

	private float AddButton(string label, Action action, bool primary, float x, float y) {
		if (_used == _buttons.Count) {
			PillButton created = new();
			_buttons.Add(created);
			AddChild(created);
		}

		PillButton button = _buttons[_used++];
		button.SetText(label);
		button.Action = action;
		button.Primary = primary;
		button.Enabled = !_busy;
		button.Visible = true;
		return button.Place(x, y, ButtonHeight * Scale);
	}

	private float Measure(Canvas painter, string label) => painter.GetUi(13f, strong: true).Measure(label) + (32f * Scale);

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		float scale = Scale;
		float left = Padding * scale;
		float right = Wide - (Padding * scale);
		float y = top + (24f * scale);
		JamStatus jam = Connect.Jam;
		JamSession? session = jam.Session;

		_used = 0;

		painter.Text(painter.GetUi(32f, strong: true), "Jam", left, y, 48f * scale, Theme.Foreground);
		y += 56f * scale;

		if (_status is { } status) {
			painter.Text(painter.GetUi(13f), status, left, y, 24f * scale, Theme.DescriptionForeground);
			y += 32f * scale;
		}

		bool manage = session is not null && (session.IsOwner || session.CanManage);
		_join.Visible = session is null;
		_queueOnly.Visible = manage;
		_volumeControl.Visible = manage && session!.VolumeControl != "UNAVAILABLE";

		if (session is null) {
			y = Description(painter, "Listen together in real time. Everyone in a Jam can add songs to the queue.", y);
			AddButton("Start a Jam", () => Run("Starting Jam...", Connect.StartJamAsync, "Couldn't start a Jam. Make sure Tempo is playing."), true, left, y);
			y += (ButtonHeight + SectionGap) * scale;

			y = Section(painter, "Join a Jam", y);
			float entryHeight = 36f * scale;
			_join.SetBounds(left, y, MathF.Min(right - left, 480f * scale), entryHeight);
			y += entryHeight + (SectionGap * scale);
		}
		else {
			y = SessionHeader(painter, session, y);

			if (session.IsOwner && jam.Requests.Length > 0) y = Requests(painter, jam.Requests, y);

			y = Members(painter, session, y);

			if (manage) {
				y = Section(painter, "Jam settings", y);
				y = Row(painter, _queueOnly, session.QueueOnly, "Only add to queue", "Guests can add songs but can't skip, pause or reorder.", y);

				if (_volumeControl.Visible) y = Row(painter, _volumeControl, session.VolumeControl == "ENABLED", "Guests can control volume", "Let people in the Jam change the volume.", y);

				y += SectionGap * scale;
			}
		}

		for (int i = _used; i < _buttons.Count; i++) _buttons[i].Visible = false;

		return y;
	}

	private float SessionHeader(Canvas painter, JamSession session, float y) {
		float scale = Scale;
		float left = Padding * scale;
		string host = session.IsOwner ? "Your Jam" : $"{session.Owner?.Name ?? "Someone"}'s Jam";
		string detail = session.HostDeviceName.Length > 0 ? $"{session.Members.Length} listening  ·  Playing on {session.HostDeviceName}" : $"{session.Members.Length} listening";
		bool invite = session.CanInvite || session.IsOwner;

		painter.Text(painter.GetUi(20f, strong: true), host, left, y, 32f * scale, Theme.Foreground);
		y += 32f * scale;
		y = Description(painter, detail, y);

		float x = left;
		float gap = 8f * scale;

		if (invite) x += AddButton("Copy invite link", () => {
			if (Connect.Jam.Session is { } current) Tempo.Core.Native.Clipboard.SetText(current.InviteLink);

			_status = "Invite link copied.";
			Refresh();
		}, true, x, y) + gap;

		if (session.CanAskUpgrade) x += AddButton("Ask to control", () => Run("Asking the host...", Connect.RequestJamUpgradeAsync, "Couldn't send the request."), false, x, y) + gap;

		if (session.IsOwner) AddButton("End Jam", () => Run("Ending Jam...", Connect.EndJamAsync, "Couldn't end the Jam."), false, x, y);
		else AddButton("Leave", () => Run("Leaving Jam...", Connect.LeaveJamAsync, "Couldn't leave the Jam."), false, x, y);

		y += (ButtonHeight + 4f) * scale;

		if (invite) {
			painter.Text(painter.GetUi(12f), session.InviteLink, left, y + (8f * scale), 20f * scale, Theme.DescriptionForeground);
			y += 28f * scale;
		}

		return y + (SectionGap * scale);
	}

	private float Requests(Canvas painter, JamRequest[] requests, float y) {
		float scale = Scale;
		float left = Padding * scale;
		float right = Wide - (Padding * scale);

		y = Section(painter, "Requests", y);

		foreach (JamRequest request in requests) {
			string username = request.Username;
			string what = request.RequestType.Contains("UPGRADE", StringComparison.Ordinal) ? "wants to control playback" : "wants to join";
			painter.Text(painter.GetUi(14f), username, left, y + (6f * scale), 22f * scale, Theme.Foreground);
			painter.Text(painter.GetUi(12f), what, left, y + (28f * scale), 20f * scale, Theme.DescriptionForeground);

			float top = y + (((RowHeight - ButtonHeight) / 2f) * scale);
			float decline = Measure(painter, "Decline");
			float accept = Measure(painter, "Accept");
			AddButton("Decline", () => Run("Declining...", cancellation => Connect.RejectJamRequestAsync(username, cancellation), "Couldn't decline that request."), false, right - decline, top);
			AddButton("Accept", () => Run("Accepting...", cancellation => Connect.AcceptJamRequestAsync(username, cancellation), "Couldn't accept that request."), true, right - decline - accept - (8f * scale), top);
			y += RowHeight * scale;
		}

		if (requests.Length > 1) {
			AddButton("Decline all", () => Run("Declining all...", Connect.RejectAllJamRequestsAsync, "Couldn't decline requests."), false, left, y);
			y += ButtonHeight * scale;
		}

		return y + (SectionGap * scale);
	}

	private float Members(Canvas painter, JamSession session, float y) {
		float scale = Scale;
		float left = Padding * scale;
		float right = Wide - (Padding * scale);
		float avatar = 40f * scale;
		bool canRemove = session.IsOwner || session.CanRemove;

		y = Section(painter, "In this Jam", y);

		foreach (JamMember member in session.Members) {
			float top = y + (((MemberHeight * scale) - avatar) / 2f);

			if (member.ImageUrl is { } image) painter.Image(image, left, top, avatar, avatar, avatar / 2f);
			else {
				painter.FillCircle(left + (avatar / 2f), top + (avatar / 2f), avatar / 2f, Theme.ButtonSecondaryBackground);
				string initial = member.Name.Length > 0 ? member.Name[..1].ToUpperInvariant() : "?";
				ITextFont font = painter.GetUi(16f, strong: true);
				painter.Text(font, initial, left + ((avatar - font.Measure(initial)) / 2f), top, avatar, Theme.Foreground);
			}

			string name = member.IsAnonymous ? "Guest" : member.Name.Length > 0 ? member.Name : member.Username;

			if (member.IsCurrentUser) name += " (you)";

			string role = member.Id == session.OwnerId ? "Host" : member.ListenMode ? "Listening" : "Can control";
			float textLeft = left + avatar + (12f * scale);
			painter.Text(painter.GetUi(14f), name, textLeft, y + (8f * scale), 22f * scale, Theme.Foreground);
			painter.Text(painter.GetUi(12f), role, textLeft, y + (30f * scale), 20f * scale, Theme.DescriptionForeground);

			if (canRemove && member.Id != session.OwnerId && !member.IsCurrentUser) {
				string id = member.Id;
				AddButton("Remove", () => Run("Removing...", cancellation => Connect.KickJamMemberAsync(id, cancellation), "Couldn't remove that person."), false, right - Measure(painter, "Remove"), y + (((MemberHeight - ButtonHeight) / 2f) * scale));
			}

			y += MemberHeight * scale;
		}

		if (canRemove && session.Members.Length > 2) {
			AddButton("Remove everyone", () => Run("Removing everyone...", Connect.KickAllJamMembersAsync, "Couldn't remove participants."), false, left, y + (8f * scale));
			y += (ButtonHeight + 8f) * scale;
		}

		return y + (SectionGap * scale);
	}

	private float Description(Canvas painter, string text, float y) {
		painter.Text(painter.GetUi(13f), text, (Padding * Scale), y, 24f * Scale, Theme.DescriptionForeground);
		return y + (32f * Scale);
	}

	private float Section(Canvas painter, string title, float y) {
		painter.Text(painter.GetUi(20f, strong: true), title, (Padding * Scale), y, 36f * Scale, Theme.Foreground);
		return y + (40f * Scale);
	}

	private float Row(Canvas painter, Switch toggle, bool on, string title, string description, float y) {
		float scale = Scale;
		float height = RowHeight * scale;
		float left = (Padding * scale);

		painter.Text(painter.GetUi(14f), title, left, y + (6f * scale), 22f * scale, Theme.Foreground);
		painter.Text(painter.GetUi(12f), description, left, y + (28f * scale), 20f * scale, Theme.DescriptionForeground);

		toggle.Checked = on;
		toggle.Enabled = !_busy;
		toggle.SetBounds(Wide - (Padding * scale) - (Switch.Width * scale), y, Switch.Width * scale, height);

		return y + height;
	}
}
