using Tempo.Common.Render;

namespace Tempo.Shell.Services;

public sealed class TextWrap
{
	private readonly List<string> _lines = [];
	private string? _text;
	private float _width;
	private int _limit;

	public List<string> Lines(ITextFont font, string text, float width, int limit) {
		if (ReferenceEquals(text, _text) && width == _width && limit == _limit) return _lines;

		_text = text;
		_width = width;
		_limit = limit;
		_lines.Clear();

		string line = string.Empty;
		bool cut = false;

		foreach (string word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) {
			string candidate = line.Length == 0 ? word : $"{line} {word}";

			if (line.Length == 0 || font.Measure(candidate) <= width) {
				line = candidate;
				continue;
			}

			_lines.Add(line);
			line = word;
			cut = _lines.Count == limit;

			if (cut) break;
		}

		if (!cut && line.Length > 0) _lines.Add(line);

		if (!cut) return _lines;

		string last = _lines[^1];

		while (last.Length > 0 && font.Measure(last + "…") > width) last = last[..^1];

		_lines[^1] = last.TrimEnd() + "…";
		return _lines;
	}
}
