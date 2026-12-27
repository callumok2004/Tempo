using System.Runtime.InteropServices;

namespace Tempo.Voice.Audio;

internal static unsafe partial class CoreAudio
{
	public const int Capture = 1;
	public const int Console = 0;
	public const uint ActiveDevices = 1;
	public const uint InProcess = 1;
	public const uint AutoConvert = 0x80000000;
	public const uint BestResampler = 0x08000000;
	public const uint SilentBuffer = 2;
	public const ushort FloatFormat = 3;
	public const ushort StringValue = 31;

	public static readonly Guid EnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
	public static readonly Guid EnumeratorId = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
	public static readonly Guid AudioClientId = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
	public static readonly Guid CaptureClientId = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");
	public static readonly PropertyKey FriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
	public static readonly PropertyKey EnumeratorName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 24);

	[StructLayout(LayoutKind.Sequential)]
	public readonly struct PropertyKey(Guid format, uint id)
	{
		public readonly Guid Format = format;
		public readonly uint Id = id;
	}

	[StructLayout(LayoutKind.Sequential)]
	public struct PropertyValue
	{
		public ushort Type;
		public ushort Reserved1;
		public uint Reserved2;
		public nint Value;
		public nint Extra;
	}

	[StructLayout(LayoutKind.Sequential, Pack = 2)]
	public struct WaveFormat
	{
		public ushort Tag;
		public ushort Channels;
		public uint SampleRate;
		public uint BytesPerSecond;
		public ushort BlockAlign;
		public ushort BitsPerSample;
		public ushort ExtraSize;
	}

	[LibraryImport("ole32.dll")]
	public static partial int CoInitializeEx(nint reserved, uint mode);

	[LibraryImport("ole32.dll")]
	public static partial void CoUninitialize();

	[LibraryImport("ole32.dll")]
	public static partial int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid id, out nint instance);

	[LibraryImport("ole32.dll")]
	public static partial void CoTaskMemFree(nint memory);

	[LibraryImport("ole32.dll")]
	public static partial int PropVariantClear(ref PropertyValue value);

	private static void** Methods(nint instance) => *(void***)instance;

	public static void Release(ref nint instance) {
		if (instance == 0) return;

		((delegate* unmanaged<nint, uint>)Methods(instance)[2])(instance);
		instance = 0;
	}

	public static int EnumAudioEndpoints(nint enumerator, out nint devices) {
		nint result = 0;
		int status = ((delegate* unmanaged<nint, int, uint, nint*, int>)Methods(enumerator)[3])(enumerator, Capture, ActiveDevices, &result);
		devices = result;
		return status;
	}

	public static int GetDefaultAudioEndpoint(nint enumerator, out nint device) {
		nint result = 0;
		int status = ((delegate* unmanaged<nint, int, int, nint*, int>)Methods(enumerator)[4])(enumerator, Capture, Console, &result);
		device = result;
		return status;
	}

	public static int GetDevice(nint enumerator, string id, out nint device) {
		nint result = 0;
		int status;

		fixed (char* text = id) status = ((delegate* unmanaged<nint, char*, nint*, int>)Methods(enumerator)[5])(enumerator, text, &result);

		device = result;
		return status;
	}

	public static uint GetCount(nint devices) {
		uint count = 0;
		return ((delegate* unmanaged<nint, uint*, int>)Methods(devices)[3])(devices, &count) >= 0 ? count : 0;
	}

	public static nint GetItem(nint devices, uint index) {
		nint device = 0;
		return ((delegate* unmanaged<nint, uint, nint*, int>)Methods(devices)[4])(devices, index, &device) >= 0 ? device : 0;
	}

	public static int Activate(nint device, Guid id, out nint client) {
		nint result = 0;
		int status = ((delegate* unmanaged<nint, Guid*, uint, nint, nint*, int>)Methods(device)[3])(device, &id, InProcess, 0, &result);
		client = result;
		return status;
	}

	public static string GetId(nint device) {
		char* id = null;

		if (((delegate* unmanaged<nint, char**, int>)Methods(device)[5])(device, &id) < 0) return string.Empty;

		string text = new(id);
		CoTaskMemFree((nint)id);
		return text;
	}

	public static string GetProperty(nint device, PropertyKey key) {
		nint store = 0;

		if (((delegate* unmanaged<nint, uint, nint*, int>)Methods(device)[4])(device, 0, &store) < 0) return string.Empty;

		PropertyValue value = default;
		string text = string.Empty;

		if (((delegate* unmanaged<nint, PropertyKey*, PropertyValue*, int>)Methods(store)[5])(store, &key, &value) >= 0) {
			if (value.Type == StringValue) text = new string((char*)value.Value);

			PropVariantClear(ref value);
		}

		Release(ref store);
		return text;
	}

	public static int Initialize(nint client, uint flags, long duration, WaveFormat format) => ((delegate* unmanaged<nint, int, uint, long, long, WaveFormat*, Guid*, int>)Methods(client)[3])(client, 0, flags, duration, 0, &format, null);

	public static int Start(nint client) => ((delegate* unmanaged<nint, int>)Methods(client)[10])(client);

	public static int Stop(nint client) => ((delegate* unmanaged<nint, int>)Methods(client)[11])(client);

	public static int GetService(nint client, Guid id, out nint service) {
		nint result = 0;
		int status = ((delegate* unmanaged<nint, Guid*, nint*, int>)Methods(client)[14])(client, &id, &result);
		service = result;
		return status;
	}

	public static int GetBuffer(nint capture, out float* data, out uint frames, out uint flags) {
		float* samples = null;
		uint count = 0;
		uint state = 0;
		int status = ((delegate* unmanaged<nint, float**, uint*, uint*, ulong*, ulong*, int>)Methods(capture)[3])(capture, &samples, &count, &state, null, null);
		data = samples;
		frames = count;
		flags = state;
		return status;
	}

	public static int ReleaseBuffer(nint capture, uint frames) => ((delegate* unmanaged<nint, uint, int>)Methods(capture)[4])(capture, frames);
}
