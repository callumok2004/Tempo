using Tempo.Common;
using Tempo.Shell.Services;

namespace Tempo.Shell;

public sealed class ShellApplication : ITempoApplication
{
	public int Run(string[] args) {
		ShellRoot root = new();
		Session.OnStateChanged(() => Host.Post(root.SessionChanged));
		Player.OnChanged(() => {
			HomeAssistant.Volume(Player.GetVolume());
			Host.Post(root.PlayerChanged);
		});
		Voice.OnChanged(() => Host.Post(root.VoiceChanged));
		Voice.OnCommand(command => Host.Post(() => root.Voiced(command)));
		Host.Post(VoiceSettings.Apply);
		Session.Start();
		return Host.Run(root, root);
	}
}
