using System.Globalization;
using System.Runtime.InteropServices;

using DWrite = Vortice.DirectWrite;

namespace Tempo.Render;

internal sealed unsafe class FallbackSource : SharpGen.Runtime.CallbackBase, DWrite.IDWriteTextAnalysisSource
{
	private readonly char* _text = (char*)NativeMemory.Alloc(2, sizeof(char));
	private readonly char* _locale = Native(CultureInfo.CurrentUICulture.Name);
	private uint _length;

	private static char* Native(string value) {
		char* buffer = (char*)NativeMemory.Alloc((nuint)value.Length + 1, sizeof(char));
		value.AsSpan().CopyTo(new Span<char>(buffer, value.Length));
		buffer[value.Length] = '\0';
		return buffer;
	}

	public uint Set(int codePoint) {
		if (codePoint < 0x10000) {
			_text[0] = (char)codePoint;
			_length = 1;
			return _length;
		}

		int offset = codePoint - 0x10000;
		_text[0] = (char)(0xD800 + (offset >> 10));
		_text[1] = (char)(0xDC00 + (offset & 0x3FF));
		_length = 2;
		return _length;
	}

	public uint GetTextAtPosition(uint textPosition, nint textString) {
		if (textPosition >= _length) {
			*(char**)textString = null;
			return 0;
		}

		*(char**)textString = _text + textPosition;
		return _length - textPosition;
	}

	public uint GetTextBeforePosition(uint textPosition, nint textString) {
		if (textPosition == 0 || textPosition > _length) {
			*(char**)textString = null;
			return 0;
		}

		*(char**)textString = _text;
		return textPosition;
	}

	public DWrite.ReadingDirection GetParagraphReadingDirection() => DWrite.ReadingDirection.LeftToRight;

	public uint GetLocaleName(uint textPosition, nint localeName) {
		*(char**)localeName = _locale;
		return textPosition < _length ? _length - textPosition : 0;
	}

	public void GetNumberSubstitution(uint textPosition, out uint textLength, out DWrite.IDWriteNumberSubstitution numberSubstitution) {
		textLength = textPosition < _length ? _length - textPosition : 0;
		numberSubstitution = null!;
	}

	protected override void DisposeCore(bool disposing) {
		NativeMemory.Free(_text);
		NativeMemory.Free(_locale);
		base.DisposeCore(disposing);
	}
}
