using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Chrome;

public sealed class AccountButton : Panel
{
	private readonly Menu _menu = new();
	private readonly Action _openSettings;
	private Entity? _profile;
	private bool _loading;

	public AccountButton(Action openSettings) => _openSettings = openSettings;

	private static bool SignedOut => Session.GetState() is SessionState.Disconnected or SessionState.Failed;

	public void Load() {
		if (_profile is not null && Session.GetState() == SessionState.Disconnected) {
			_profile = null;
			Repaint();
		}

		if (_loading || _profile is not null || Session.GetState() != SessionState.Connected) return;

		_loading = true;

		_ = Task.Run(async () => {
			try {
				Entity? profile = await Catalog.GetProfileAsync(CancellationToken.None);
				Host.Post(() => {
					_profile = profile;
					_loading = false;
					Repaint();
				});
			}
			catch (Exception exception) {
				Tempo.Core.Log.Write($"Profile failed: {exception.Message}");
				Host.Post(() => _loading = false);
			}
		});
	}

	public override void OnCursorEntered() {
		Tooltip.Hover(this, _profile?.Name ?? Session.GetUsername());
		Repaint();
	}

	public override void OnCursorExited() {
		Tooltip.Leave(this);
		Repaint();
	}

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return false;

		Tooltip.Leave(this);
		_menu.Clear();
		_menu.Add(new MenuItem("Account", action: OpenAccount));

		if (_profile is { Uri.Length: > 0 } profile) _menu.Add(new MenuItem("Profile", action: () => Navigator.Open?.Invoke(profile.Uri)));

		_menu.Add(new MenuItem("Settings", action: _openSettings));
		_menu.AddSeparator();
		_menu.Add(SignedOut ? new MenuItem("Log in", action: Session.Start) : new MenuItem("Log out", action: Session.SignOut));
		_menu.Open(ScreenX, ScreenY + Tall + (4f * Scale));
		return true;
	}

	private static void OpenAccount() => Open("https://www.spotify.com/account/overview/");

	private static void Open(string url) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

	public override void Paint(IPainter painter) {
		float scale = Scale;
		float size = MathF.Min(Wide, Tall);
		float centreX = ScreenX + (Wide / 2f);
		float centreY = ScreenY + (Tall / 2f);

		painter.FillCircle(centreX, centreY, size / 2f, IsCursorOver ? Theme.HoverOverlay.Over(Theme.ButtonSecondaryBackground) : Theme.ButtonSecondaryBackground);

		float inner = size - (8f * scale);

		if (_profile?.ImageUrl is { } avatar) {
			Images.Draw(painter, avatar, centreX - (inner / 2f), centreY - (inner / 2f), inner, inner, inner / 2f, this);
			return;
		}

		string name = _profile?.Name ?? Session.GetUsername() ?? "?";
		ReadOnlySpan<char> initial = [name.Length > 0 ? char.ToUpperInvariant(name[0]) : '?'];
		painter.FillCircle(centreX, centreY, inner / 2f, Theme.Accent);
		ITextFont font = painter.GetUi(14f, strong: true);
		Draw.Text(painter, font, initial, centreX - (font.Measure(initial) / 2f), ScreenY, Tall, Theme.WindowBackground);
	}
}
