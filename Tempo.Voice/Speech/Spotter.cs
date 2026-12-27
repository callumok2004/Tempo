using System.Numerics.Tensors;

namespace Tempo.Voice.Speech;

internal sealed class Spotter
{
	private const int Bands = Filterbank.Bands / 2;
	private const int Width = 96;
	private const int Taps = 5;
	private const int Stride = 2;

	private static readonly int[] Spacings = [1, 1, 2, 2, 4, 4];

	private readonly float[] _input = new float[Taps * Bands];
	private readonly float[][] _histories = Array.ConvertAll(Spacings, static spacing => new float[GetSpan(spacing) * Width]);
	private int _frames;

	public float Score { get; private set; }

	private static int GetSpan(int spacing) => ((Taps - 1) * spacing) + 1;

	private static unsafe ReadOnlySpan<float> OpenWeights() {
		using UnmanagedMemoryStream weights = (UnmanagedMemoryStream)typeof(Spotter).Assembly.GetManifestResourceStream("spotter.bin")!;
		return new ReadOnlySpan<float>(weights.PositionPointer, (int)(weights.Length / sizeof(float)));
	}

	public void Reset() {
		Array.Clear(_input);

		foreach (float[] history in _histories) Array.Clear(history);

		_frames = 0;
		Score = float.NegativeInfinity;
	}

	public void Accept(ReadOnlySpan<float> bands) {
		Span<float> input = _input.AsSpan(_frames % Taps * Bands, Bands);

		for (int i = 0; i < Bands; i++) input[i] = (((bands[2 * i] + bands[(2 * i) + 1]) / 2f) + 8f) / 3f;

		if (_frames++ % Stride == 0) Update(_frames / Stride);
	}

	private void Update(int step) {
		ReadOnlySpan<float> weights = OpenWeights();
		Span<float> values = stackalloc float[Width];
		Span<float> mixed = stackalloc float[Width];
		Span<float> added = stackalloc float[Width];
		Take(ref weights).CopyTo(values);

		for (int tap = 0; tap < Taps; tap++)
			foreach (float value in _input.AsSpan((_frames + tap) % Taps * Bands, Bands)) AddScaled(ref weights, value, values);

		TensorPrimitives.Max(values, 0f, values);

		for (int i = 0; i < Spacings.Length; i++) {
			Span<float> history = _histories[i];
			int span = GetSpan(Spacings[i]);
			values.CopyTo(history[(step % span * Width)..]);
			mixed.Clear();

			for (int tap = 0; tap < Taps; tap++) TensorPrimitives.MultiplyAdd(history.Slice((step + 1 + (tap * Spacings[i])) % span * Width, Width), Take(ref weights), mixed, mixed);

			Take(ref weights).CopyTo(added);

			foreach (float value in mixed) AddScaled(ref weights, value, added);

			TensorPrimitives.Max(added, 0f, added);
			TensorPrimitives.Add(values, added, values);
		}

		Score = TensorPrimitives.Dot(values, Take(ref weights)) + weights[0];
	}

	private static ReadOnlySpan<float> Take(ref ReadOnlySpan<float> weights) {
		ReadOnlySpan<float> row = weights[..Width];
		weights = weights[Width..];
		return row;
	}

	private static void AddScaled(ref ReadOnlySpan<float> weights, float factor, scoped Span<float> values) => TensorPrimitives.MultiplyAdd(Take(ref weights), factor, values, values);
}
