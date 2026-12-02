using Tempo.Common;

namespace Tempo.Shell;

public sealed class ShellApplication : ITempoApplication
{
	public int Run(string[] args) {
		ShellRoot root = new();
		Session.OnStateChanged(() => Host.Post(root.SessionChanged));
		Player.OnChanged(() => Host.Post(root.PlayerChanged));
		Session.Start();
		return Host.Run(root, root);
	}
}
