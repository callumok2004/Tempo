using System.Text;

using Tempo.Core;
using Tempo.Theming;

namespace Tempo.Shell.Services;

public static class HomeAssistant
{
	private const int VolumeDelayMs = 500;

	private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
	private static readonly Timer VolumeTimer = new(static _ => SendVolume());

	private static (int R, int G, int B)? _lastColor;
	private static int _lastVolume = -1;
	private static int _pendingVolume = -1;

	public static void TrackColor(Color color) {
		(int R, int G, int B) rgb = (Channel(color.R), Channel(color.G), Channel(color.B));

		if (_lastColor == rgb) return;

		_lastColor = rgb;
		Post("homeAssistant.trackWebhook", $"{{\"rgb\":[{rgb.R},{rgb.G},{rgb.B}]}}");
	}

	public static void Volume(float volume) {
		int percent = (int)MathF.Round(Math.Clamp(volume, 0f, 1f) * 100f);

		if (percent == _pendingVolume) return;

		_pendingVolume = percent;
		VolumeTimer.Change(VolumeDelayMs, Timeout.Infinite);
	}

	private static void SendVolume() {
		int percent = _pendingVolume;

		if (percent == _lastVolume) return;

		_lastVolume = percent;
		Post("homeAssistant.volumeWebhook", $"{{\"volume\":{percent}}}");
	}

	private static int Channel(float value) => (int)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);

	private static void Post(string key, string json) {
		Settings settings = Settings.Current;

		if (settings.GetBoolean("homeAssistant.enabled") == false) return;

		if (settings.GetString(key) is not { Length: > 0 } url) return;

		_ = SendAsync(url, json);
	}

	private static async Task SendAsync(string url, string json) {
		try {
			using StringContent content = new(json, Encoding.UTF8, "application/json");
			using HttpResponseMessage response = await Http.PostAsync(url, content).ConfigureAwait(false);
		}
		catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or UriFormatException or InvalidOperationException) {
		}
	}
}
