using System.Numerics.Tensors;

using Tempo.Voice.Audio;

namespace Tempo.Voice.Speech;

internal sealed class Filterbank
{
	public const int Bands = Conformer.Bands;
	public const int Hop = AudioCapture.SampleRate / 100;

	private const int Window = 400;
	private const int Transform = 512;
	private const int Half = Transform / 2;
	private const int Capacity = 4096;
	private const float Emphasis = 0.97f;
	private const float Smallest = 5.9604645e-8f;

	private static readonly float[] Shape = CreateWindow();
	private static readonly float[] Cosines = CreateWave(MathF.Cos);
	private static readonly float[] Sines = CreateWave(MathF.Sin);
	private static readonly (int Start, float[] Weights)[] Filters = CreateFilters();

	private readonly float[] _samples = new float[Capacity];
	private readonly float[] _frame = new float[Transform];
	private readonly float[] _real = new float[Half];
	private readonly float[] _imaginary = new float[Half];
	private readonly float[] _power = new float[Half];
	private int _length = Window / 2;
	private float _last;

	public int Free => Capacity - _length;

	public void Accept(ReadOnlySpan<float> samples) {
		Span<float> target = _samples.AsSpan(_length, samples.Length);
		TensorPrimitives.MultiplyAdd(samples[..^1], -Emphasis, samples[1..], target[1..]);
		target[0] = samples[0] - (Emphasis * _last);
		_last = samples[^1];
		_length += samples.Length;
	}

	public bool Read(Span<float> bands) {
		if (_length < Window) return false;

		TensorPrimitives.Multiply(_samples.AsSpan(0, Window), Shape, _frame);
		_frame.AsSpan(Window).Clear();
		_length -= Hop;
		_samples.AsSpan(Hop, _length).CopyTo(_samples);
		Measure();

		for (int i = 0; i < Bands; i++) {
			(int start, float[] weights) = Filters[i];
			bands[i] = TensorPrimitives.Dot(weights, _power.AsSpan(start, weights.Length)) + Smallest;
		}

		TensorPrimitives.Log(bands, bands);
		return true;
	}

	public void Reset() {
		_samples.AsSpan(0, Window / 2).Clear();
		_length = Window / 2;
		_last = 0f;
	}

	private void Measure() {
		Span<float> real = _real;
		Span<float> imaginary = _imaginary;

		for (int i = 0, reversed = 0; i < Half; i++) {
			real[reversed] = _frame[2 * i];
			imaginary[reversed] = _frame[(2 * i) + 1];
			int bit = Half >> 1;

			while ((reversed & bit) != 0) {
				reversed ^= bit;
				bit >>= 1;
			}

			reversed |= bit;
		}

		for (int size = 2; size <= Half; size <<= 1) {
			int half = size >> 1;
			int step = Transform / size;

			for (int start = 0; start < Half; start += size)
				for (int i = 0; i < half; i++) {
					int low = start + i;
					int high = low + half;
					float cosine = Cosines[i * step];
					float sine = Sines[i * step];
					float x = (real[high] * cosine) + (imaginary[high] * sine);
					float y = (imaginary[high] * cosine) - (real[high] * sine);
					real[high] = real[low] - x;
					imaginary[high] = imaginary[low] - y;
					real[low] += x;
					imaginary[low] += y;
				}
		}

		_power[0] = (real[0] + imaginary[0]) * (real[0] + imaginary[0]);

		for (int i = 1; i < Half; i++) {
			int mirror = Half - i;
			float evenReal = (real[i] + real[mirror]) / 2f;
			float evenImaginary = (imaginary[i] - imaginary[mirror]) / 2f;
			float oddReal = (imaginary[i] + imaginary[mirror]) / 2f;
			float oddImaginary = (real[mirror] - real[i]) / 2f;
			float x = evenReal + (oddReal * Cosines[i]) + (oddImaginary * Sines[i]);
			float y = evenImaginary + (oddImaginary * Cosines[i]) - (oddReal * Sines[i]);
			_power[i] = (x * x) + (y * y);
		}
	}

	private static float[] CreateWindow() {
		float[] window = new float[Window];

		for (int i = 0; i < Window; i++) window[i] = 0.5f - (0.5f * MathF.Cos(2f * MathF.PI * i / (Window - 1)));

		return window;
	}

	private static float[] CreateWave(Func<float, float> wave) {
		float[] values = new float[Half];

		for (int i = 0; i < Half; i++) values[i] = wave(2f * MathF.PI * i / Transform);

		return values;
	}

	private static double Pitch(double frequency) => frequency < 1000 ? frequency * 3 / 200 : 15 + (27 * Math.Log(frequency / 1000) / Math.Log(6.4));

	private static double Frequency(double pitch) => pitch < 15 ? pitch * 200 / 3 : 1000 * Math.Exp((pitch - 15) * Math.Log(6.4) / 27);

	private static (int, float[])[] CreateFilters() {
		(int, float[])[] filters = new (int, float[])[Bands];
		double step = Pitch(AudioCapture.SampleRate / 2) / (Bands + 1);

		for (int band = 0; band < Bands; band++) {
			double left = Frequency(band * step);
			double centre = Frequency((band + 1) * step);
			double right = Frequency((band + 2) * step);
			List<float> weights = [];
			int start = 0;

			for (int i = 0; i < Half; i++) {
				double frequency = i * (double)AudioCapture.SampleRate / Transform;
				double weight = Math.Min((frequency - left) / (centre - left), (right - frequency) / (right - centre));

				if (weight <= 0) continue;

				if (weights.Count == 0) start = i;

				weights.Add((float)(weight * 2 / (right - left)));
			}

			filters[band] = (start, [.. weights]);
		}

		return filters;
	}
}
