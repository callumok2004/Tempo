global using static Tempo.Render.TempoDllMain;

using Tempo.Common;
using Tempo.Common.Render;

using Microsoft.Extensions.DependencyInjection;

namespace Tempo.Render;

[TempoComponent]
public static class TempoDllMain
{
	[Dependency] public static IRenderDevice Device { get; private set; } = null!;

	[Dependency] public static IFontSet Fonts { get; private set; } = null!;

	[Dependency] public static IFrameStats Stats { get; private set; } = null!;

	[Dependency] public static IAmbient Background { get; private set; } = NullAmbient.Instance;

	public static void Link(IServiceCollection services) {
		services.AddSingleton<IFrameStats, FrameStats>();
		services.AddSingleton<IRenderSystem, RenderSystem>();
	}
}
