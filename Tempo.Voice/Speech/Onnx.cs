using System.Runtime.InteropServices;

namespace Tempo.Voice.Speech;

internal sealed unsafe partial class Onnx : IDisposable
{
	public const int Float = 1;
	public const int Long = 7;

	private const uint ApiVersion = 20;
	private const int QuietLog = 3;
	private const int ArenaAllocator = 1;
	private const int DefaultMemory = 0;

	private const int OptimizeResources = 3;

	private nint _library;
	private readonly void** _api;
	private nint _environment;
	private nint _options;
	private nint _memory;

	private enum Method
	{
		GetErrorMessage = 2,
		CreateEnvironment = 3,
		CreateSession = 7,
		Run = 9,
		CreateOptions = 10,
		DisableMemoryPattern = 17,
		DisableArena = 19,
		SetThreads = 24,
		GetInputCount = 30,
		GetInputType = 33,
		GetInputName = 36,
		CreateTensor = 49,
		GetTensorInfo = 55,
		GetElementType = 60,
		GetRank = 61,
		GetDimensions = 62,
		CreateMemoryInfo = 69,
		FreeMemory = 76,
		GetAllocator = 78,
		ReleaseEnvironment = 92,
		ReleaseStatus = 93,
		ReleaseMemoryInfo = 94,
		ReleaseSession = 95,
		ReleaseValue = 96,
		ReleaseType = 98,
		ReleaseOptions = 100,
	}

	public Onnx() {
		_library = NativeLibrary.Load("onnxruntime", typeof(Onnx).Assembly, null);

		try {
			void** entry = ((delegate* unmanaged<void**>)NativeLibrary.GetExport(_library, "OrtGetApiBase"))();
			_api = (void**)((delegate* unmanaged<uint, nint>)entry[0])(ApiVersion);

			if (_api is null) throw new InvalidOperationException("The speech engine is too old");

			nint created = 0;

			fixed (byte* name = "Tempo"u8) Check(((delegate* unmanaged<int, byte*, nint*, nint>)Get(Method.CreateEnvironment))(QuietLog, name, &created));

			_environment = created;
			Check(((delegate* unmanaged<nint*, nint>)Get(Method.CreateOptions))(&created));
			_options = created;
			Check(((delegate* unmanaged<nint, nint>)Get(Method.DisableMemoryPattern))(_options));
			Check(((delegate* unmanaged<nint, nint>)Get(Method.DisableArena))(_options));
			Check(((delegate* unmanaged<nint, int, nint>)Get(Method.SetThreads))(_options, 1));
			Check(((delegate* unmanaged<int, int, nint*, nint>)Get(Method.CreateMemoryInfo))(ArenaAllocator, DefaultMemory, &created));
			_memory = created;
		}
		catch {
			Dispose();
			throw;
		}
	}

	private void* Get(Method method) => _api[(int)method];

	private void Check(nint status) {
		if (status == 0) return;

		string message = Marshal.PtrToStringUTF8(((delegate* unmanaged<nint, nint>)Get(Method.GetErrorMessage))(status)) ?? string.Empty;
		Release(Method.ReleaseStatus, ref status);
		throw new InvalidOperationException(message);
	}

	private void Release(Method method, ref nint instance) {
		if (instance != 0) ((delegate* unmanaged<nint, void>)Get(method))(instance);

		instance = 0;
	}

	public nint Open(string path) {
		nint session = 0;

		fixed (char* file = path) Check(((delegate* unmanaged<nint, char*, nint, nint*, nint>)Get(Method.CreateSession))(_environment, file, _options, &session));

		return session;
	}

	public void CloseSession(ref nint session) => Release(Method.ReleaseSession, ref session);

	public void CloseTensor(ref nint tensor) => Release(Method.ReleaseValue, ref tensor);

	public int CountInputs(nint session) {
		nuint count = 0;
		Check(((delegate* unmanaged<nint, nuint*, nint>)Get(Method.GetInputCount))(session, &count));
		return (int)count;
	}

	public string GetInputName(nint session, int index) {
		nint allocator = 0;
		nint name = 0;
		Check(((delegate* unmanaged<nint*, nint>)Get(Method.GetAllocator))(&allocator));
		Check(((delegate* unmanaged<nint, nuint, nint, nint*, nint>)Get(Method.GetInputName))(session, (nuint)index, allocator, &name));
		string text = Marshal.PtrToStringUTF8(name) ?? string.Empty;
		Check(((delegate* unmanaged<nint, nint, nint>)Get(Method.FreeMemory))(allocator, name));
		return text;
	}

	public long[] GetInputShape(nint session, int index, out int type) {
		nint described = 0;
		nint info = 0;
		nuint rank = 0;
		int element = 0;
		Check(((delegate* unmanaged<nint, nuint, nint*, nint>)Get(Method.GetInputType))(session, (nuint)index, &described));
		Check(((delegate* unmanaged<nint, nint*, nint>)Get(Method.GetTensorInfo))(described, &info));
		Check(((delegate* unmanaged<nint, int*, nint>)Get(Method.GetElementType))(info, &element));
		Check(((delegate* unmanaged<nint, nuint*, nint>)Get(Method.GetRank))(info, &rank));
		long[] shape = new long[rank];

		fixed (long* sizes = shape) Check(((delegate* unmanaged<nint, long*, nuint, nint>)Get(Method.GetDimensions))(info, sizes, rank));

		Release(Method.ReleaseType, ref described);

		foreach (ref long size in shape.AsSpan()) size = Math.Max(1, size);

		type = element;
		return shape;
	}

	public nint CreateTensor(void* data, nuint bytes, ReadOnlySpan<long> shape, int type) {
		nint tensor = 0;

		fixed (long* sizes = shape) Check(((delegate* unmanaged<nint, void*, nuint, long*, nuint, int, nint*, nint>)Get(Method.CreateTensor))(_memory, data, bytes, sizes, (nuint)shape.Length, type, &tensor));

		return tensor;
	}

	public void Run(nint session, ReadOnlySpan<nint> inputNames, ReadOnlySpan<nint> inputs, ReadOnlySpan<nint> outputNames, ReadOnlySpan<nint> outputs) {
		fixed (nint* names = inputNames, values = inputs, resultNames = outputNames, results = outputs) Check(((delegate* unmanaged<nint, nint, nint*, nint*, nuint, nint*, nuint, nint*, nint>)Get(Method.Run))(session, 0, names, values, (nuint)inputs.Length, resultNames, (nuint)outputs.Length, results));
	}

	public void Dispose() {
		if (_library == 0) return;

		if (_api is not null) {
			Release(Method.ReleaseMemoryInfo, ref _memory);
			Release(Method.ReleaseOptions, ref _options);
			Release(Method.ReleaseEnvironment, ref _environment);
		}

		NativeLibrary.Free(_library);
		_library = 0;
		ulong request = 1;
		HeapSetInformation(0, OptimizeResources, in request, sizeof(ulong));
	}

	[LibraryImport("kernel32.dll")]
	private static partial int HeapSetInformation(nint heap, int kind, in ulong request, nuint size);
}
