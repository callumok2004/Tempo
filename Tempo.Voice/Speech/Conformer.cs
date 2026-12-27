using System.Numerics.Tensors;
using System.Runtime.InteropServices;

namespace Tempo.Voice.Speech;

internal sealed unsafe class Conformer : IDisposable
{
	public const int Bands = 80;
	public const int Tokens = 1025;
	public const int FramesPerResult = 8;
	public const int LongestFrames = 1200;

	private const int Width = 512;
	private const int Heads = 8;
	private const int HeadWidth = Width / Heads;
	private const int Hidden = 4 * Width;
	private const int LayerCount = 17;
	private const int Reach = 4;
	private const int Taps = (2 * Reach) + 1;
	private const int Channels = 256;
	private const int Side = 3;
	private const int Tiles = Side * Side;
	private const int Pitches = Bands / FramesPerResult;
	private const int Slice = 4;
	private const int CoarseRows = (2 * Slice) + 1;
	private const int FineRows = (2 * CoarseRows) + 1;
	private const int LongestResults = LongestFrames / FramesPerResult;
	private const int ShortenSize = Channels * Pitches * ((4 * FineRows) + (4 * CoarseRows) + (3 * Slice));
	private const int LayerSize = (LongestResults * (Width + Hidden)) + (3 * Width);
	private const int ScratchSize = ShortenSize > LayerSize ? ShortenSize : LayerSize;
	private const int FilterSize = (3 * Channels * Tiles) + (LayerCount * Width * Taps);
	private const int SharedSize = (LongestFrames * Bands) + (LongestResults * ((9 * Width) + Tokens));
	private const int MostWorkers = 4;
	private const int Alignment = 64;
	private const int Step = Alignment / sizeof(float);
	private const int Padding = 32 * Step;
	private const float Smallest = 1e-5f;

	private static readonly float[] Rates = CreateRates();

	private readonly ModelFile _file;
	private readonly Crew _crew;
	private readonly Layer[] _layers = new Layer[LayerCount];
	private readonly float* _arena;
	private int _used;

	private readonly Pair _open;
	private readonly Pair _halve;
	private readonly Pair _halveAgain;
	private readonly Weights _mix;
	private readonly Weights _mixAgain;
	private readonly Weights _enter;
	private readonly Weights _exit;

	private readonly float* _input;
	private readonly float* _values;
	private readonly float* _places;
	private readonly float* _queries;
	private readonly float* _keys;
	private readonly float* _contents;
	private readonly float* _offsets;
	private readonly float* _gated;
	private readonly float* _scores;
	private readonly float* _scratch;
	private int _frames;
	private int _results;

	private readonly struct Pair(float* weights, float* bias)
	{
		public readonly float* Weights = weights;
		public readonly float* Bias = bias;
	}

	private readonly struct FeedForward(Pair norm, Weights grow, Weights shrink)
	{
		public readonly Pair Norm = norm;
		public readonly Weights Grow = grow;
		public readonly Weights Shrink = shrink;
	}

	private struct Layer
	{
		public FeedForward First;
		public Pair AttentionNorm;
		public Weights Query;
		public Weights Key;
		public Weights Content;
		public Weights Place;
		public Weights Join;
		public float* KeyBias;
		public float* PlaceBias;
		public Pair ConvolutionNorm;
		public Weights Gate;
		public Pair Smooth;
		public Weights Merge;
		public FeedForward Second;
		public Pair Norm;
	}

	public Conformer(string path) {
		int workers = Math.Clamp(Environment.ProcessorCount / 2, 1, MostWorkers);
		_file = new ModelFile(path);
		_arena = (float*)NativeMemory.AlignedAlloc((nuint)(FilterSize + SharedSize + (workers * ScratchSize) + Padding) * sizeof(float), Alignment);

		try {
			_open = GetFilter($"/pre_encode/conv/conv.0", Channels, Tiles);
			_halve = GetFilter($"/pre_encode/conv/conv.2", Channels, Tiles);
			_mix = _file.GetConvolution($"/pre_encode/conv/conv.3");
			_halveAgain = GetFilter($"/pre_encode/conv/conv.5", Channels, Tiles);
			_mixAgain = _file.GetConvolution($"/pre_encode/conv/conv.6");
			_enter = _file.GetLinear($"/pre_encode/out", $"encoder.pre_encode.out.bias");
			_exit = _file.GetConvolution($"/decoder_layers/decoder_layers.0");

			for (int i = 0; i < LayerCount; i++) _layers[i] = GetLayer(i);

			_input = Allocate(LongestFrames * Bands);
			_values = Allocate(LongestResults * Width);
			_places = Allocate(2 * LongestResults * Width);
			_queries = Allocate(LongestResults * Width);
			_keys = Allocate(LongestResults * Width);
			_contents = Allocate(LongestResults * Width);
			_offsets = Allocate(2 * LongestResults * Width);
			_gated = Allocate(LongestResults * Width);
			_scores = Allocate(LongestResults * Tokens);
			_scratch = Allocate(workers * ScratchSize);
			_crew = new Crew(workers, Work);
		}
		catch {
			Dispose();
			throw;
		}
	}

	public Span<float> Input => new(_input, LongestFrames * Bands);

	private static float[] CreateRates() {
		float[] rates = new float[Width / 2];

		for (int i = 0; i < rates.Length; i++) rates[i] = MathF.Exp(-2f * i * MathF.Log(10000f) / Width);

		return rates;
	}

	private float* Allocate(int count) {
		float* memory = _arena + _used;
		_used += (count + Step - 1) / Step * Step;
		return memory;
	}

	private Pair GetFilter(Name node, int channels, int taps) {
		Weights weights = _file.GetConvolution(node);
		float* values = Allocate(channels * taps);

		for (int channel = 0; channel < channels; channel++)
			for (int tap = 0; tap < taps; tap++) values[(tap * channels) + channel] = (weights.Values[(channel * taps) + tap] - weights.Zero) * weights.Scale;

		return new Pair(values, weights.Bias);
	}

	private Pair GetNorm(int layer, string name) => new(_file.GetFloats($"encoder.layers.{layer}.norm_{name}.weight"), _file.GetFloats($"encoder.layers.{layer}.norm_{name}.bias"));

	private FeedForward GetFeedForward(int layer, string name) => new(GetNorm(layer, name), _file.GetLinear($"/layers.{layer}/{name}/linear1", $"encoder.layers.{layer}.{name}.linear1.bias"), _file.GetLinear($"/layers.{layer}/{name}/linear2", $"encoder.layers.{layer}.{name}.linear2.bias"));

	private Weights GetAttention(int layer, string name) => _file.GetLinear($"/layers.{layer}/self_attn/linear_{name}", $"encoder.layers.{layer}.self_attn.linear_{name}.bias");

	private Layer GetLayer(int layer) => new() {
		First = GetFeedForward(layer, "feed_forward1"),
		AttentionNorm = GetNorm(layer, "self_att"),
		Query = GetAttention(layer, "q"),
		Key = GetAttention(layer, "k"),
		Content = GetAttention(layer, "v"),
		Place = _file.GetLinear($"/layers.{layer}/self_attn/linear_pos"),
		Join = GetAttention(layer, "out"),
		KeyBias = _file.GetFloats($"encoder.layers.{layer}.self_attn.pos_bias_u"),
		PlaceBias = _file.GetFloats($"encoder.layers.{layer}.self_attn.pos_bias_v"),
		ConvolutionNorm = GetNorm(layer, "conv"),
		Gate = _file.GetConvolution($"/layers.{layer}/conv/pointwise_conv1"),
		Smooth = GetFilter($"/layers.{layer}/conv/depthwise_conv", Width, Taps),
		Merge = _file.GetConvolution($"/layers.{layer}/conv/pointwise_conv2"),
		Second = GetFeedForward(layer, "feed_forward2"),
		Norm = GetNorm(layer, "out"),
	};

	public ReadOnlySpan<float> Scores => new(_scores, _results * Tokens);

	public void Run(int frames) {
		_frames = frames;
		_results = Halve(Halve(Halve(frames)));
		_crew.Run();
	}

	private static int Halve(int length) => (length + 1) / 2;

	private void Work(int worker) {
		float* scratch = _scratch + (worker * ScratchSize);
		(int first, int last) = _crew.Share(_results, worker);
		(int firstPlace, int lastPlace) = _crew.Share((2 * _results) - 1, worker);
		int count = last - first;
		float* values = _values + (first * Width);

		for (int from = first; from < last; from += Slice) Shorten(from, Math.Min(last, from + Slice), scratch);

		Locate(firstPlace, lastPlace);

		foreach (ref readonly Layer layer in _layers.AsSpan()) {
			Feed(layer.First, values, count, scratch);
			Normalize(layer.AttentionNorm, values, scratch, count);
			Kernel.Expand(layer.Query, Width, Width, scratch, count, _queries + (first * Width));
			Kernel.Expand(layer.Key, Width, Width, scratch, count, _keys + (first * Width));
			Kernel.Expand(layer.Content, Width, Width, scratch, count, _contents + (first * Width));
			Kernel.Expand(layer.Place, Width, Width, _places + (firstPlace * Width), lastPlace - firstPlace, _offsets + (firstPlace * Width));
			_crew.Meet();
			Attend(layer, first, last, scratch);
			Gate(layer, first, last, scratch);
			_crew.Meet();
			Smooth(layer, first, last, scratch);
			Feed(layer.Second, values, count, scratch);
			Normalize(layer.Norm, values, values, count);
		}

		float* scores = _scores + (first * Tokens);
		Kernel.Reduce(_exit, Width, Tokens, values, count, scores);

		for (int i = 0; i < count; i++) {
			Span<float> row = new(scores + (i * Tokens), Tokens);
			Span<float> odds = new(scratch, Tokens);
			TensorPrimitives.Subtract(row, TensorPrimitives.Max<float>(row), row);
			TensorPrimitives.Exp(row, odds);
			TensorPrimitives.Subtract(row, MathF.Log(TensorPrimitives.Sum<float>(odds)), row);
		}
	}

	private void Shorten(int first, int last, float* scratch) {
		int firstCoarse = Math.Max(0, (2 * first) - 1);
		int lastCoarse = Math.Min(Halve(Halve(_frames)), 2 * last);
		int firstFine = Math.Max(0, (2 * firstCoarse) - 1);
		int lastFine = Math.Min(Halve(_frames), 2 * lastCoarse);
		int coarse = (lastCoarse - firstCoarse) * 2 * Pitches;
		int rows = last - first;

		float* fine = scratch;
		float* halved = fine + (FineRows * 4 * Pitches * Channels);
		float* mixed = halved + (CoarseRows * 2 * Pitches * Channels);
		float* thinned = mixed + (CoarseRows * 2 * Pitches * Channels);
		float* shortened = thinned + (Slice * Pitches * Channels);
		float* turned = shortened + (Slice * Pitches * Channels);

		Open(firstFine, lastFine, fine);
		Thin(_halve, fine, firstFine, lastFine, firstCoarse, lastCoarse, 2 * Pitches, halved);
		Kernel.Reduce(_mix, Channels, Channels, halved, coarse, mixed);
		Rectify(mixed, coarse * Channels);
		Thin(_halveAgain, mixed, firstCoarse, lastCoarse, first, last, Pitches, thinned);
		Kernel.Reduce(_mixAgain, Channels, Channels, thinned, rows * Pitches, shortened);
		Rectify(shortened, rows * Pitches * Channels);

		for (int row = 0; row < rows; row++)
			for (int pitch = 0; pitch < Pitches; pitch++)
				for (int channel = 0; channel < Channels; channel++) turned[(((row * Channels) + channel) * Pitches) + pitch] = shortened[(((row * Pitches) + pitch) * Channels) + channel];

		Kernel.Expand(_enter, Channels * Pitches, Width, turned, rows, _values + (first * Width));
	}

	private void Open(int first, int last, float* result) {
		for (int row = first; row < last; row++)
			for (int pitch = 0; pitch < Bands / 2; pitch++, result += Channels) {
				new ReadOnlySpan<float>(_open.Bias, Channels).CopyTo(new Span<float>(result, Channels));

				for (int tile = 0; tile < Tiles; tile++) {
					int frame = (2 * row) - 1 + (tile / Side);
					int band = (2 * pitch) - 1 + (tile % Side);

					if (frame >= 0 && frame < _frames && band is >= 0 and < Bands) Kernel.AddScaled(_open.Weights + (tile * Channels), _input[(frame * Bands) + band], result, Channels);
				}

				Rectify(result, Channels);
			}
	}

	private static void Thin(in Pair filter, float* source, int firstSource, int lastSource, int first, int last, int pitches, float* result) {
		for (int row = first; row < last; row++)
			for (int pitch = 0; pitch < pitches; pitch++, result += Channels) {
				new ReadOnlySpan<float>(filter.Bias, Channels).CopyTo(new Span<float>(result, Channels));

				for (int tile = 0; tile < Tiles; tile++) {
					int above = (2 * row) - 1 + (tile / Side);
					int beside = (2 * pitch) - 1 + (tile % Side);

					if (above >= firstSource && above < lastSource && beside >= 0 && beside < 2 * pitches) Kernel.AddProduct(filter.Weights + (tile * Channels), source + ((((above - firstSource) * 2 * pitches) + beside) * Channels), result, Channels);
				}
			}
	}

	private void Locate(int first, int last) {
		for (int i = first; i < last; i++) {
			float* row = _places + (i * Width);

			for (int j = 0; j < Rates.Length; j++) (row[2 * j], row[(2 * j) + 1]) = MathF.SinCos((_results - 1 - i) * Rates[j]);
		}
	}

	private static void Feed(in FeedForward feed, float* values, int count, float* scratch) {
		float* hidden = scratch + (count * Width);
		Normalize(feed.Norm, values, scratch, count);
		Kernel.Expand(feed.Grow, Width, Hidden, scratch, count, hidden);
		Swish(hidden, count * Hidden);
		Kernel.Expand(feed.Shrink, Hidden, Width, hidden, count, scratch);
		Kernel.AddScaled(scratch, 0.5f, values, count * Width);
	}

	private void Attend(in Layer layer, int first, int last, float* scratch) {
		int count = last - first;
		float* joined = scratch + (count * Width);
		float* query = joined + (count * Width);
		float* place = query + Width;
		Span<float> odds = new(place + Width, _results);
		new Span<float>(joined, count * Width).Clear();

		for (int i = first; i < last; i++) {
			ReadOnlySpan<float> asked = new(_queries + (i * Width), Width);
			TensorPrimitives.Add(asked, new ReadOnlySpan<float>(layer.KeyBias, Width), new Span<float>(query, Width));
			TensorPrimitives.Add(asked, new ReadOnlySpan<float>(layer.PlaceBias, Width), new Span<float>(place, Width));

			for (int at = 0; at < Width; at += HeadWidth) {
				float* offsets = _offsets + ((_results - 1 - i) * Width) + at;

				for (int j = 0; j < odds.Length; j++) odds[j] = Kernel.DotTwo(query + at, _keys + (j * Width) + at, place + at, offsets + (j * Width), HeadWidth) / Heads;

				TensorPrimitives.Subtract(odds, TensorPrimitives.Max<float>(odds), odds);
				TensorPrimitives.SoftMax(odds, odds);

				for (int j = 0; j < odds.Length; j++) Kernel.AddScaled(_contents + (j * Width) + at, odds[j], joined + ((i - first) * Width) + at, HeadWidth);
			}
		}

		Kernel.Expand(layer.Join, Width, Width, joined, count, scratch);
		Kernel.AddScaled(scratch, 1f, _values + (first * Width), count * Width);
	}

	private void Gate(in Layer layer, int first, int last, float* scratch) {
		int count = last - first;
		float* gates = scratch + (count * Width);
		Normalize(layer.ConvolutionNorm, _values + (first * Width), scratch, count);
		Kernel.Reduce(layer.Gate, Width, 2 * Width, scratch, count, gates);

		for (int i = 0; i < count; i++) {
			Span<float> gate = new(gates + (((2 * i) + 1) * Width), Width);
			TensorPrimitives.Sigmoid(gate, gate);
			TensorPrimitives.Multiply(new ReadOnlySpan<float>(gates + (2 * i * Width), Width), gate, new Span<float>(_gated + ((first + i) * Width), Width));
		}
	}

	private void Smooth(in Layer layer, int first, int last, float* scratch) {
		int count = last - first;
		float* smoothed = scratch + (count * Width);

		for (int i = first; i < last; i++) {
			float* row = smoothed + ((i - first) * Width);
			new ReadOnlySpan<float>(layer.Smooth.Bias, Width).CopyTo(new Span<float>(row, Width));

			for (int tap = Math.Max(0, Reach - i); tap < Taps && i - Reach + tap < _results; tap++) Kernel.AddProduct(layer.Smooth.Weights + (tap * Width), _gated + ((i - Reach + tap) * Width), row, Width);
		}

		Swish(smoothed, count * Width);
		Kernel.Reduce(layer.Merge, Width, Width, smoothed, count, scratch);
		Kernel.AddScaled(scratch, 1f, _values + (first * Width), count * Width);
	}

	private static void Normalize(in Pair scale, float* source, float* result, int count) {
		ReadOnlySpan<float> weights = new(scale.Weights, Width);
		ReadOnlySpan<float> bias = new(scale.Bias, Width);

		for (int i = 0; i < count; i++) {
			ReadOnlySpan<float> from = new(source + (i * Width), Width);
			Span<float> to = new(result + (i * Width), Width);
			TensorPrimitives.Subtract(from, TensorPrimitives.Sum(from) / Width, to);
			TensorPrimitives.Divide(to, MathF.Sqrt((TensorPrimitives.SumOfSquares<float>(to) / Width) + Smallest), to);
			TensorPrimitives.MultiplyAdd(to, weights, bias, to);
		}
	}

	private static void Swish(float* values, int count) {
		Span<float> gates = stackalloc float[Width];

		for (int i = 0; i < count; i += Width) {
			Span<float> row = new(values + i, Width);
			TensorPrimitives.Sigmoid(row, gates);
			TensorPrimitives.Multiply(row, gates, row);
		}
	}

	private static void Rectify(float* values, int count) {
		Span<float> row = new(values, count);
		TensorPrimitives.Max(row, 0f, row);
	}

	public void Dispose() {
		NativeMemory.AlignedFree(_arena);
		_file.Dispose();
	}
}
