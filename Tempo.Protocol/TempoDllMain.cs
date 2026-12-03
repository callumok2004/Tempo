using Tempo.Common;
using Tempo.Common.Spotify;

using Microsoft.Extensions.DependencyInjection;

namespace Tempo.Protocol;

[TempoComponent]
public static class TempoDllMain
{
	public static void Link(IServiceCollection services) => services.AddSingleton<ISession, Session>().AddSingleton<IContent, Content.ContentService>().AddSingleton<ICatalog, Pathfinder.PathfinderCatalog>().AddSingleton<IConnect, Connect.ConnectState>();
}
