using System.Net;
using System.Text;

namespace Tempo.Protocol.Pathfinder;

public static class Html
{
	public static string Strip(string? text) {
		if (text is not { Length: > 0 }) return string.Empty;

		if (!text.Contains('<')) return WebUtility.HtmlDecode(text);

		StringBuilder builder = new(text.Length);
		bool tag = false;

		foreach (char character in text) {
			if (character == '<') tag = true;
			else if (character == '>') tag = false;
			else if (!tag) builder.Append(character);
		}

		return WebUtility.HtmlDecode(builder.ToString());
	}
}
