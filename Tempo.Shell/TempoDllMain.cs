global using static Tempo.Shell.TempoDllMain;

using Tempo.Common;
using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;

using Microsoft.Extensions.DependencyInjection;

namespace Tempo.Shell;

[TempoComponent]
public static class TempoDllMain
{
	[Dependency] public static IUiHost Host { get; private set; } = null!;

	[Dependency] public static IRenderSystem Renders { get; private set; } = null!;

	[Dependency] public static ISession Session { get; private set; } = null!;

	[Dependency] public static IPlayer Player { get; private set; } = null!;

	[Dependency] public static ICatalog Catalog { get; private set; } = null!;

	public static void Link(IServiceCollection services) => services.AddSingleton<ITempoApplication, ShellApplication>();
}
