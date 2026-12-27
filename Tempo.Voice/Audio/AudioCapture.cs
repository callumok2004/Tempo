using Tempo.Common.Voice;

namespace Tempo.Voice.Audio;

internal sealed unsafe class AudioCapture : IDisposable
{
	public const int SampleRate = 16000;

	private const long BufferDuration = 20_000_000;

	private nint _client;
	private nint _capture;

	private AudioCapture(nint client, nint capture) {
		_client = client;
		_capture = capture;
	}

	public static Microphone[] List() {
		if (CoreAudio.CoCreateInstance(CoreAudio.EnumeratorClass, 0, CoreAudio.InProcess, CoreAudio.EnumeratorId, out nint enumerator) < 0) return [];

		Microphone[] found = [];

		if (CoreAudio.EnumAudioEndpoints(enumerator, out nint devices) >= 0) {
			found = new Microphone[CoreAudio.GetCount(devices)];

			for (uint i = 0; i < found.Length; i++) {
				nint device = CoreAudio.GetItem(devices, i);
				found[i] = device == 0 ? new Microphone(string.Empty, string.Empty) : new Microphone(CoreAudio.GetId(device), CoreAudio.GetProperty(device, CoreAudio.FriendlyName));
				CoreAudio.Release(ref device);
			}

			CoreAudio.Release(ref devices);
		}

		CoreAudio.Release(ref enumerator);
		return Array.FindAll(found, static microphone => microphone.Id.Length > 0);
	}

	public static AudioCapture? Open(string? id, out string? error) {
		error = "No microphone found";

		if (CoreAudio.CoCreateInstance(CoreAudio.EnumeratorClass, 0, CoreAudio.InProcess, CoreAudio.EnumeratorId, out nint enumerator) < 0) return null;

		int status = id is null ? CoreAudio.GetDefaultAudioEndpoint(enumerator, out nint device) : CoreAudio.GetDevice(enumerator, id, out device);
		CoreAudio.Release(ref enumerator);

		if (status < 0) return null;

		if (id is null && CoreAudio.GetProperty(device, CoreAudio.EnumeratorName).StartsWith("BTH", StringComparison.OrdinalIgnoreCase)) {
			error = "The default microphone is Bluetooth, pick one";
			CoreAudio.Release(ref device);
			return null;
		}

		status = CoreAudio.Activate(device, CoreAudio.AudioClientId, out nint client);
		CoreAudio.Release(ref device);
		nint capture = 0;

		if (status >= 0) status = CoreAudio.Initialize(client, CoreAudio.AutoConvert | CoreAudio.BestResampler, BufferDuration, new CoreAudio.WaveFormat { Tag = CoreAudio.FloatFormat, Channels = 1, SampleRate = SampleRate, BytesPerSecond = SampleRate * sizeof(float), BlockAlign = sizeof(float), BitsPerSample = 32 });

		if (status >= 0) status = CoreAudio.GetService(client, CoreAudio.CaptureClientId, out capture);

		if (status >= 0) status = CoreAudio.Start(client);

		if (status >= 0) {
			error = null;
			return new AudioCapture(client, capture);
		}

		CoreAudio.Release(ref capture);
		CoreAudio.Release(ref client);
		error = (uint)status == 0x80070005 ? "Windows is blocking the microphone" : $"Couldn't open the microphone (0x{status:X8})";
		return null;
	}

	public int Read(Span<float> destination) {
		int total = 0;

		while (total < destination.Length) {
			int status = CoreAudio.GetBuffer(_capture, out float* data, out uint frames, out uint flags);

			if (status < 0) return -1;

			if (frames == 0) break;

			if (frames > destination.Length - total) {
				CoreAudio.ReleaseBuffer(_capture, 0);
				break;
			}

			Span<float> target = destination.Slice(total, (int)frames);

			if ((flags & CoreAudio.SilentBuffer) != 0) target.Clear();
			else new ReadOnlySpan<float>(data, (int)frames).CopyTo(target);

			CoreAudio.ReleaseBuffer(_capture, frames);
			total += (int)frames;
		}

		return total;
	}

	public void Dispose() {
		if (_client != 0) CoreAudio.Stop(_client);

		CoreAudio.Release(ref _capture);
		CoreAudio.Release(ref _client);
	}
}
