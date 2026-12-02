using Microsoft.Extensions.DependencyInjection;

using Tempo.Common;

namespace Tempo.Launcher;

public static class Program
{
	[STAThread]
	public static int Main(string[] args) => new TempoBuilder().WithAssembly("Tempo.Render").WithAssembly("Tempo.UI").WithAssembly("Tempo.Player").WithAssembly("Tempo.Protocol").WithAssembly("Tempo.Shell").Build().GetRequiredService<ITempoApplication>().Run(args);
}
