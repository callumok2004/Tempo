using System.Numerics.Tensors;

namespace Tempo.Voice.Speech;

internal sealed class Recognizer
{
	private const float Smallest = 1e-5f;

	private readonly string _model;
	private readonly BeamSearch _search;
	private readonly Phrasebook _phrases;
	private Conformer? _network;

	public Recognizer(string directory) {
		_model = Path.Combine(directory, "model.onnx");

		if (!File.Exists(_model)) throw new FileNotFoundException("The voice model is missing", _model);

		Lexicon lexicon = new(Path.Combine(directory, "tokens.txt"));
		_search = new BeamSearch(lexicon);
		_phrases = new Phrasebook(lexicon);
	}

	public ReadOnlySpan<char> Text => _search.Text;

	public int Steps { get; private set; }

	public int StepOf(int letter) => _search.StepOf(letter);

	public string Match(int first, int last, out float cost) => _phrases.Match(_network!.Scores[(first * Conformer.Tokens)..(last * Conformer.Tokens)], out cost);

	public float FindName(int from, int to, out int first, out int last) {
		float cost = _phrases.Find(_network!.Scores[(from * Conformer.Tokens)..(to * Conformer.Tokens)], out first, out last);
		(first, last) = (first + from, last + from);
		return cost;
	}

	public void Read(ReadOnlySpan<float> frames) {
		_network ??= new Conformer(_model);
		Normalize(frames, _network.Input[..frames.Length]);
		_network.Run(frames.Length / Filterbank.Bands);
		Steps = _network.Scores.Length / Conformer.Tokens;
		_search.Read(_network.Scores);
	}

	private static void Normalize(ReadOnlySpan<float> frames, Span<float> input) {
		int count = frames.Length / Filterbank.Bands;
		Span<float> means = stackalloc float[Filterbank.Bands];
		Span<float> spreads = stackalloc float[Filterbank.Bands];
		means.Clear();
		spreads.Clear();

		for (int at = 0; at < frames.Length; at += Filterbank.Bands) TensorPrimitives.Add(means, frames.Slice(at, Filterbank.Bands), means);

		TensorPrimitives.Divide(means, count, means);

		for (int at = 0; at < frames.Length; at += Filterbank.Bands) {
			Span<float> row = input.Slice(at, Filterbank.Bands);
			TensorPrimitives.Subtract(frames.Slice(at, Filterbank.Bands), means, row);
			TensorPrimitives.MultiplyAdd(row, row, spreads, spreads);
		}

		for (int band = 0; band < Filterbank.Bands; band++) spreads[band] = MathF.Sqrt(spreads[band] / (count - 1)) + Smallest;

		for (int at = 0; at < frames.Length; at += Filterbank.Bands) TensorPrimitives.Divide(input.Slice(at, Filterbank.Bands), spreads, input.Slice(at, Filterbank.Bands));
	}

	public void Close() {
		_network?.Dispose();
		_network = null;
	}
}
