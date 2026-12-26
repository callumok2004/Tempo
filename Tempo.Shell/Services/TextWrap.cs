using System.Buffers;
using System.Runtime.InteropServices;

using Tempo.Common.Render;

namespace Tempo.Shell.Services;

public sealed class TextWrap
{
	private readonly List<ReadOnlyMemory<char>> _lines = [];
	private ITextFont? _font;
	private string? _text;
	private string _flat = string.Empty;
	private float _width;
	private int _limit;

	public ReadOnlySpan<ReadOnlyMemory<char>> Lines(ITextFont font, string text, float width, int limit) {
		if (!ReferenceEquals(text, _text)) _flat = Flatten(text);
		else if (ReferenceEquals(font, _font) && width == _width && limit == _limit) return CollectionsMarshal.AsSpan(_lines);

		_font = font;
		_text = text;
		_width = width;
		_limit = limit;
		_lines.Clear();
		Break(font, width, limit);
		return CollectionsMarshal.AsSpan(_lines);
	}

	private void Break(ITextFont font, float width, int limit) {
		ReadOnlySpan<char> flat = _flat;
		int start = 0;
		int end = 0;

		for (int next = 0; next < flat.Length;) {
			int space = flat[next..].IndexOf(' ');
			int stop = space < 0 ? flat.Length : next + space;

			if (end == start || font.Measure(flat[start..stop]) <= width) {
				end = stop;
				next = stop + 1;
				continue;
			}

			if (_lines.Count + 1 == limit) {
				_lines.Add(Truncate(font, flat[start..end], width).AsMemory());
				return;
			}

			_lines.Add(_flat.AsMemory(start, end - start));
			start = end = next;
		}

		if (end > start) _lines.Add(_flat.AsMemory(start, end - start));
	}

	private static string Truncate(ITextFont font, ReadOnlySpan<char> line, float width) {
		const string Ellipsis = "…";
		float room = width - font.Measure(Ellipsis);

		while (line.Length > 0 && font.Measure(line) > room) line = line[..^1];

		return string.Concat(line.TrimEnd(), Ellipsis);
	}

	private static string Flatten(string text) {
		char[] buffer = ArrayPool<char>.Shared.Rent(text.Length);
		int length = 0;

		foreach (char character in text) {
			if (!char.IsWhiteSpace(character)) buffer[length++] = character;
			else if (length > 0 && buffer[length - 1] != ' ') buffer[length++] = ' ';
		}

		if (length > 0 && buffer[length - 1] == ' ') length--;

		ReadOnlySpan<char> flat = buffer.AsSpan(0, length);
		string result = flat.SequenceEqual(text) ? text : new string(flat);
		ArrayPool<char>.Shared.Return(buffer);
		return result;
	}
}
