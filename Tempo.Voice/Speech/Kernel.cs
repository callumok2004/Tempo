using System.Numerics.Tensors;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Tempo.Voice.Speech;

internal static unsafe class Kernel
{
	private const int Floats = 4;
	private const int Shorts = 8;
	private const int Group = 8;
	private const int Block = 256;
	private const int Batch = 16;
	private const int WidestWeight = byte.MaxValue;

	public static void Expand(in Weights weights, int inputs, int outputs, float* input, int rows, float* output) {
		short* steps = stackalloc short[Batch * inputs];
		short* wide = stackalloc short[Group * Block];
		float* scales = stackalloc float[Batch];

		for (; rows > 0; rows -= Batch, input += Batch * inputs, output += Batch * outputs) {
			int count = Math.Min(rows, Batch);
			int* sums = (int*)output;
			new Span<int>(sums, count * outputs).Clear();
			Quantize(input, inputs, count, steps, scales);

			for (int from = 0; from < outputs; from += Block)
				for (int first = 0; first < inputs; first += Group) {
					for (int i = 0; i < Group; i += 2) Interleave(weights.Values + ((first + i) * outputs) + from, outputs, weights.Zero, wide + (i * Block));

					for (int row = 0; row < count; row++) AddProducts((int*)(steps + (row * inputs) + first), wide, sums + (row * outputs) + from);
				}

			for (int row = 0; row < count; row++) Scale(sums + (row * outputs), scales[row] * weights.Scale, weights.Bias, output + (row * outputs), outputs);
		}
	}

	public static void Reduce(in Weights weights, int inputs, int outputs, float* input, int rows, float* output) {
		short* steps = stackalloc short[Batch * inputs];
		short* wide = stackalloc short[inputs];
		float* scales = stackalloc float[Batch];

		for (; rows > 0; rows -= Batch, input += Batch * inputs, output += Batch * outputs) {
			int count = Math.Min(rows, Batch);
			Quantize(input, inputs, count, steps, scales);

			for (int i = 0; i < outputs; i++) {
				Widen(weights.Values + (i * inputs), weights.Zero, wide, inputs);
				int row = 0;

				for (; row <= count - 4; row += 4) {
					Vector128<float> sums = Vector128.ConvertToSingle(DotFour(wide, steps + (row * inputs), inputs)) * Vector128.Load(scales + row);

					for (int j = 0; j < 4; j++) output[((row + j) * outputs) + i] = (sums[j] * weights.Scale) + weights.Bias[i];
				}

				for (; row < count; row++) output[(row * outputs) + i] = (DotOne(wide, steps + (row * inputs), inputs) * scales[row] * weights.Scale) + weights.Bias[i];
			}
		}
	}

	private static void Quantize(float* input, int length, int rows, short* steps, float* scales) {
		float most = Math.Min(short.MaxValue, (int.MaxValue / (WidestWeight * length)) - 1);

		for (int row = 0; row < rows; row++, input += length, steps += length) {
			ReadOnlySpan<float> values = new(input, length);
			float largest = MathF.Max(TensorPrimitives.Max(values), -TensorPrimitives.Min(values));
			scales[row] = largest / most;
			Vector128<float> factor = Vector128.Create(largest > 0f ? most / largest : 0f);

			for (int i = 0; i < length; i += Shorts) Sse2.PackSignedSaturate(Sse2.ConvertToVector128Int32(Vector128.Load(input + i) * factor), Sse2.ConvertToVector128Int32(Vector128.Load(input + i + Floats) * factor)).Store(steps + i);
		}
	}

	private static void Interleave(byte* values, int stride, int zero, short* wide) {
		Vector128<short> zeros = Vector128.Create((short)zero);

		for (int i = 0; i < Block; i += Shorts, wide += 2 * Shorts) {
			Vector128<short> first = Vector128.WidenLower(Vector128.CreateScalarUnsafe(*(ulong*)(values + i)).AsByte()).AsInt16() - zeros;
			Vector128<short> second = Vector128.WidenLower(Vector128.CreateScalarUnsafe(*(ulong*)(values + stride + i)).AsByte()).AsInt16() - zeros;
			Sse2.UnpackLow(first, second).Store(wide);
			Sse2.UnpackHigh(first, second).Store(wide + Shorts);
		}
	}

	private static void Widen(byte* values, int zero, short* wide, int length) {
		Vector128<short> zeros = Vector128.Create((short)zero);

		for (int i = 0; i < length; i += Shorts) (Vector128.WidenLower(Vector128.CreateScalarUnsafe(*(ulong*)(values + i)).AsByte()).AsInt16() - zeros).Store(wide + i);
	}

	private static void AddProducts(int* pairs, short* wide, int* sums) {
		Vector128<short> a = Vector128.Create(pairs[0]).AsInt16();
		Vector128<short> b = Vector128.Create(pairs[1]).AsInt16();
		Vector128<short> c = Vector128.Create(pairs[2]).AsInt16();
		Vector128<short> d = Vector128.Create(pairs[3]).AsInt16();

		for (int i = 0; i < Block; i += Floats, wide += Shorts) {
			Vector128<int> sum = Vector128.Load(sums + i) + Sse2.MultiplyAddAdjacent(Vector128.Load(wide), a);
			sum += Sse2.MultiplyAddAdjacent(Vector128.Load(wide + (2 * Block)), b);
			sum += Sse2.MultiplyAddAdjacent(Vector128.Load(wide + (4 * Block)), c);
			sum += Sse2.MultiplyAddAdjacent(Vector128.Load(wide + (6 * Block)), d);
			sum.Store(sums + i);
		}
	}

	private static Vector128<int> DotFour(short* wide, short* steps, int length) {
		short* second = steps + length;
		short* third = second + length;
		short* fourth = third + length;
		Vector128<int> a = default, b = default, c = default, d = default;

		for (int i = 0; i < length; i += Shorts) {
			Vector128<short> weights = Vector128.Load(wide + i);
			a += Sse2.MultiplyAddAdjacent(Vector128.Load(steps + i), weights);
			b += Sse2.MultiplyAddAdjacent(Vector128.Load(second + i), weights);
			c += Sse2.MultiplyAddAdjacent(Vector128.Load(third + i), weights);
			d += Sse2.MultiplyAddAdjacent(Vector128.Load(fourth + i), weights);
		}

		return Vector128.Create(Vector128.Sum(a), Vector128.Sum(b), Vector128.Sum(c), Vector128.Sum(d));
	}

	private static int DotOne(short* wide, short* steps, int length) {
		Vector128<int> sum = default;

		for (int i = 0; i < length; i += Shorts) sum += Sse2.MultiplyAddAdjacent(Vector128.Load(steps + i), Vector128.Load(wide + i));

		return Vector128.Sum(sum);
	}

	private static void Scale(int* sums, float scale, float* bias, float* output, int length) {
		Vector128<float> scales = Vector128.Create(scale);

		for (int i = 0; i < length; i += Floats) {
			Vector128<float> scaled = Vector128.ConvertToSingle(Vector128.Load(sums + i)) * scales;
			(bias is null ? scaled : scaled + Vector128.Load(bias + i)).Store(output + i);
		}
	}

	public static float DotTwo(float* left, float* right, float* otherLeft, float* otherRight, int length) {
		Vector128<float> a = default, b = default, c = default, d = default;

		for (int i = 0; i < length; i += 2 * Floats) {
			a = Vector128.MultiplyAddEstimate(Vector128.Load(left + i), Vector128.Load(right + i), a);
			b = Vector128.MultiplyAddEstimate(Vector128.Load(otherLeft + i), Vector128.Load(otherRight + i), b);
			c = Vector128.MultiplyAddEstimate(Vector128.Load(left + i + Floats), Vector128.Load(right + i + Floats), c);
			d = Vector128.MultiplyAddEstimate(Vector128.Load(otherLeft + i + Floats), Vector128.Load(otherRight + i + Floats), d);
		}

		return Vector128.Sum(a + b + (c + d));
	}

	public static void AddScaled(float* values, float factor, float* result, int length) {
		Vector128<float> factors = Vector128.Create(factor);

		for (int i = 0; i < length; i += Floats) Vector128.MultiplyAddEstimate(factors, Vector128.Load(values + i), Vector128.Load(result + i)).Store(result + i);
	}

	public static void AddProduct(float* left, float* right, float* result, int length) {
		for (int i = 0; i < length; i += Floats) Vector128.MultiplyAddEstimate(Vector128.Load(left + i), Vector128.Load(right + i), Vector128.Load(result + i)).Store(result + i);
	}
}
