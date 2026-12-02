namespace Tempo.Theming;

public static class Palette
{
	public readonly record struct Oklch(float L, float C, float H);

	public static Oklch ToOklch(Color color) {
		float r = Linear(color.R);
		float g = Linear(color.G);
		float b = Linear(color.B);

		float l = MathF.Cbrt((0.4122214708f * r) + (0.5363325363f * g) + (0.0514459929f * b));
		float m = MathF.Cbrt((0.2119034982f * r) + (0.6806995451f * g) + (0.1073969566f * b));
		float s = MathF.Cbrt((0.0883024619f * r) + (0.2817188376f * g) + (0.6299787005f * b));

		float lightness = (0.2104542553f * l) + (0.7936177850f * m) - (0.0040720468f * s);
		float a = (1.9779984951f * l) - (2.4285922050f * m) + (0.4505937099f * s);
		float bb = (0.0259040371f * l) + (0.7827717662f * m) - (0.8086757660f * s);

		float hue = MathF.Atan2(bb, a) * (180f / MathF.PI);

		return new Oklch(lightness, MathF.Sqrt((a * a) + (bb * bb)), hue < 0f ? hue + 360f : hue);
	}

	public static Color FromOklch(float lightness, float chroma, float hue, float alpha = 1f) {
		for (int attempt = 0; attempt < 24; attempt++) {
			float radians = hue * (MathF.PI / 180f);
			float a = chroma * MathF.Cos(radians);
			float b = chroma * MathF.Sin(radians);

			float l = lightness + (0.3963377774f * a) + (0.2158037573f * b);
			float m = lightness - (0.1055613458f * a) - (0.0638541728f * b);
			float s = lightness - (0.0894841775f * a) - (1.2914855480f * b);

			l *= l * l;
			m *= m * m;
			s *= s * s;

			float red = (4.0767416621f * l) - (3.3077115913f * m) + (0.2309699292f * s);
			float green = (-1.2684380046f * l) + (2.6097574011f * m) - (0.3413193965f * s);
			float blue = (-0.0041960863f * l) - (0.7034186147f * m) + (1.7076147010f * s);

			if (red is >= -0.0005f and <= 1.0005f && green is >= -0.0005f and <= 1.0005f && blue is >= -0.0005f and <= 1.0005f) return new Color(Gamma(red), Gamma(green), Gamma(blue), alpha);

			chroma *= 0.85f;
		}

		return new Color(Gamma(lightness), Gamma(lightness), Gamma(lightness), alpha);
	}

	private static float Linear(float channel) => channel <= 0.04045f ? channel / 12.92f : MathF.Pow((channel + 0.055f) / 1.055f, 2.4f);

	private static float Gamma(float channel) {
		channel = Math.Clamp(channel, 0f, 1f);
		return channel <= 0.0031308f ? channel * 12.92f : (1.055f * MathF.Pow(channel, 1f / 2.4f)) - 0.055f;
	}
}
