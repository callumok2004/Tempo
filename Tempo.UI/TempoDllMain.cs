global using static Tempo.UI.TempoDllMain;

using Tempo.Common;
using Tempo.Common.UI;

using Microsoft.Extensions.DependencyInjection;

namespace Tempo.UI;

[TempoComponent]
public static class TempoDllMain
{
	[Dependency] public static IAppWindow Window { get; private set; } = null!;

	public static void Link(IServiceCollection services) => services.AddSingleton<IUiHost, UiHost>();
}
