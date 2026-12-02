namespace Tempo.Common.Render;

public interface IFontSet
{
	ITextFont GetUi();
	ITextFont GetUiStrong();
	ITextFont GetUiSmall();
	ITextFont GetUiDescription();

	ITextFont GetUi(float size, bool strong = false);
	ITextFont GetUiItalic(float size) => GetUi(size);
	ITextFont GetFamily(string[] families, float size);

	float GetScale();

	bool Rescale(float scale);
}
