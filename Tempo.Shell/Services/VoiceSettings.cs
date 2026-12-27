using Tempo.Core;

namespace Tempo.Shell.Services;

public static class VoiceSettings
{
	private const string EnabledKey = "voice.enabled";
	private const string MicrophoneKey = "voice.microphone";

	public static bool Enabled => Settings.Current.GetBoolean(EnabledKey) ?? false;

	public static string? Microphone => Settings.Current.GetString(MicrophoneKey);

	public static void SetEnabled(bool enabled) {
		Settings.Current.SetValue(EnabledKey, enabled ? true : null);
		Apply();
	}

	public static void SetMicrophone(string? id) {
		if (id == Microphone) return;

		Settings.Current.SetValue(MicrophoneKey, id);
		Apply();
	}

	public static void Apply() {
		if (Enabled) Voice.Start(Microphone);
		else if (Voice.GetState() != Common.Voice.VoiceState.Off) Voice.Stop();
	}
}
