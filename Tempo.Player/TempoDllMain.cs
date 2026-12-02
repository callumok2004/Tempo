using Tempo.Common;
using Tempo.Common.Spotify;

using Microsoft.Extensions.DependencyInjection;

namespace Tempo.Player;

[TempoComponent]
public static class TempoDllMain
{
	public static void Link(IServiceCollection services) => services.AddSingleton<IPlayer, SoloistPlayer>();
}
