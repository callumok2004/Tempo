using Tempo.Common;
using Tempo.Common.Spotify;
using Tempo.Shell.Services;

namespace Tempo.Shell;

public sealed class ShellApplication : ITempoApplication
{
	public int Run(string[] args) {
		ShellRoot root = new();
		Session.OnStateChanged(() => Host.Post(root.SessionChanged));
		Player.OnChanged(change => {
			if (change != PlayerChange.Position) HomeAssistant.Volume(Player.GetVolume());

			Host.Post(change switch { PlayerChange.Position => root.PositionChanged, PlayerChange.Volume => root.VolumeChanged, _ => root.PlayerChanged });
		});
		Voice.OnChanged(() => Host.Post(root.VoiceChanged));
		Voice.OnCommand(command => Host.Post(() => root.Voiced(command)));
		Host.Post(VoiceSettings.Apply);
		Session.Start();
		return Host.Run(root, root);
	}
}
