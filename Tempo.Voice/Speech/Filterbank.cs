using System.Numerics.Tensors;

using Tempo.Voice.Audio;

namespace Tempo.Voice.Speech;

internal sealed class Filterbank
{
	public const int Bands = 80;

	private const int Window = 400;
	private const int Hop = 160;
	private const int Lead = (Window - Hop) / 2;
	private const int Transform = 512;
	private const int Half = Transform / 2;
	private const int Capacity = 4096;
	private const float Emphasis = 0.97f;
	private const float LowestFrequency = 20f;
	private const float HighestFrequency = 7600f;
	private const float Smallest = 1.1920929e-7f;

	public static readonly float Empty = MathF.Log(Smallest);

	private static readonly float[] Shape = CreateWindow();
	private static readonly float[] Cosines = CreateWave(MathF.Cos);
	private static readonly float[] Sines = CreateWave(MathF.Sin);
	private static readonly (int Start, float[] Weights)[] Filters = CreateFilters();

	private readonly float[] _samples = new float[Capacity];
	private readonly float[] _frame = new float[Transform];
	private readonly float[] _real = new float[Half];
	private readonly float[] _imaginary = new float[Half];
	private readonly float[] _power = new float[Half];
	private int _length;
	private bool _started;

	public int Free => Capacity - _length - Lead;

	public void Accept(ReadOnlySpan<float> samples) {
		samples.CopyTo(_samples.AsSpan(_length));
		_length += samples.Length;

		if (_started || _length < Lead) return;

		_samples.AsSpan(0, _length).CopyTo(_samples.AsSpan(Lead));
		_samples.AsSpan(Lead, Lead).CopyTo(_samples);
		_samples.AsSpan(0, Lead).Reverse();
		_length += Lead;
		_started = true;
	}

	public bool Read(Span<float> bands) {
		if (!_started || _length < Window) return false;

		Span<float> frame = _frame.AsSpan(0, Window);
		_samples.AsSpan(0, Window).CopyTo(frame);
		_length -= Hop;
		_samples.AsSpan(Hop, _length).CopyTo(_samples);

		TensorPrimitives.Add(frame, -TensorPrimitives.Sum(frame) / Window, frame);

		for (int i = Window - 1; i > 0; i--) frame[i] -= Emphasis * frame[i - 1];

		frame[0] -= Emphasis * frame[0];
		TensorPrimitives.Multiply(frame, Shape, frame);
		_frame.AsSpan(Window).Clear();
		Measure();

		for (int i = 0; i < Bands; i++) {
			(int start, float[] weights) = Filters[i];
			bands[i] = MathF.Log(MathF.Max(TensorPrimitives.Dot(weights, _power.AsSpan(start, weights.Length)), Smallest));
		}

		return true;
	}

	public void Reset() {
		_length = 0;
		_started = false;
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

		for (int i = 0; i < Window; i++) window[i] = (float)Math.Pow(0.5 - (0.5 * Math.Cos(2 * Math.PI * i / (Window - 1))), 0.85);

		return window;
	}

	private static float[] CreateWave(Func<float, float> wave) {
		float[] values = new float[Half];

		for (int i = 0; i < Half; i++) values[i] = wave(2f * MathF.PI * i / Transform);

		return values;
	}

	private static float Pitch(float frequency) => 1127f * MathF.Log(1f + (frequency / 700f));

	private static (int, float[])[] CreateFilters() {
		(int, float[])[] filters = new (int, float[])[Bands];
		float lowest = Pitch(LowestFrequency);
		float step = (Pitch(HighestFrequency) - lowest) / (Bands + 1);

		for (int band = 0; band < Bands; band++) {
			float left = lowest + (band * step);
			List<float> weights = [];
			int start = 0;

			for (int i = 0; i < Half; i++) {
				float pitch = Pitch(i * (float)AudioCapture.SampleRate / Transform);

				if (pitch <= left || pitch >= left + (2f * step)) continue;

				if (weights.Count == 0) start = i;

				weights.Add(1f - (MathF.Abs(pitch - left - step) / step));
			}

			filters[band] = (start, [.. weights]);
		}

		return filters;
	}
}
