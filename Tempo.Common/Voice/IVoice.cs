namespace Tempo.Common.Voice;

public enum VoiceState : byte
{
	Off,
	Waiting,
	Listening,
}

public sealed record Microphone(string Id, string Name);

public interface IVoice
{
	void Start(string? microphoneId);
	void Stop();

	VoiceState GetState();
	string? GetError();
	string GetHeard();
	float GetLevel();
	Microphone[] GetMicrophones();

	void OnChanged(Action handler);
	void OnCommand(Action<VoiceCommand> handler);
}
