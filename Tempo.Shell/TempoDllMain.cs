global using static Tempo.Shell.TempoDllMain;
global using Tempo.Shell.Chrome;
global using Tempo.Shell.Controls;
global using Tempo.Shell.Menus;
global using Tempo.Shell.Pages;
global using Tempo.Shell.Services;

using Tempo.Common;
using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Common.Voice;

using Microsoft.Extensions.DependencyInjection;

namespace Tempo.Shell;

public static class TempoDllMain
{
	[Dependency] public static IUiHost Host { get; private set; } = null!;

	[Dependency] public static IRenderSystem Renders { get; private set; } = null!;

	[Dependency] public static ISession Session { get; private set; } = null!;

	[Dependency] public static IPlayer Player { get; private set; } = null!;

	[Dependency] public static ICatalog Catalog { get; private set; } = null!;

	[Dependency] public static IContent Content { get; private set; } = null!;

	[Dependency] public static IConnect Connect { get; private set; } = null!;

	[Dependency] public static IVoice Voice { get; private set; } = null!;

	public static void Link(IServiceCollection services) => services.AddSingleton<ITempoApplication, ShellApplication>();
}
