using Microsoft.Extensions.DependencyInjection;

using Tempo.Common;

namespace Tempo.Launcher;

public static class Program
{
	[STAThread]
	public static int Main(string[] args) => new TempoBuilder().WithModule(typeof(Tempo.Render.TempoDllMain)).WithModule(typeof(Tempo.UI.TempoDllMain)).WithModule(typeof(Tempo.Player.TempoDllMain)).WithModule(typeof(Tempo.Protocol.TempoDllMain)).WithModule(typeof(Tempo.Voice.TempoDllMain)).WithModule(typeof(Tempo.Shell.TempoDllMain)).Build().GetRequiredService<ITempoApplication>().Run(args);
}
