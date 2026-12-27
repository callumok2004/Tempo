using Microsoft.Extensions.DependencyInjection;

using Tempo.Common.Voice;

namespace Tempo.Voice;

public static class TempoDllMain
{
	public static void Link(IServiceCollection services) => services.AddSingleton<IVoice, VoiceListener>();
}
