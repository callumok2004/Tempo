using System.Numerics;

using D2D = Vortice.Direct2D1;
using Color4 = Vortice.Mathematics.Color4;
using SizeI = Vortice.Mathematics.SizeI;
using Matrix5x4 = Vortice.Mathematics.Matrix5x4;

using Tempo.Theming;

namespace Tempo.Render;

public static class Backdrop
{
	public static Image? Create(RenderDevice device, Image cover, int width, int height, float blur, float brightness, float saturation) {
		if (width <= 0 || height <= 0) return null;

		D2D.ID2D1DeviceContext context = device.Context;
		D2D.BitmapProperties1 properties = new(new Vortice.DCommon.PixelFormat(Vortice.DXGI.Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96f, 96f, D2D.BitmapOptions.Target);
		D2D.ID2D1Bitmap1 target = context.CreateBitmap(new SizeI(width, height), 0, 0, properties);

		D2D.ID2D1Image previous = context.Target;
		Matrix3x2 previousTransform = context.Transform;

		try {
			float scale = MathF.Max((float)width / cover.Width, (float)height / cover.Height) * 1.1f;
			float offsetX = (width - (cover.Width * scale)) / 2f;
			float offsetY = (height - (cover.Height * scale)) / 2f;

			using D2D.Effects.GaussianBlur gaussian = new(context);
			gaussian.SetInput(0, cover.Bitmap, true);
			gaussian.StandardDeviation = blur / scale;
			gaussian.BorderMode = D2D.BorderMode.Hard;
			gaussian.Optimization = D2D.GaussianBlurOptimization.Quality;

			using D2D.Effects.ColorMatrix matrix = new(context);
			matrix.SetInputEffect(0, gaussian, true);
			matrix.Matrix = Filter(brightness, saturation);

			context.Target = target;
			context.BeginDraw();
			context.Clear(new Color4(0f, 0f, 0f, 1f));
			context.Transform = Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(offsetX, offsetY);
			context.DrawImage(matrix, D2D.InterpolationMode.Linear, D2D.CompositeMode.SourceOver);
			context.EndDraw();
		}
		finally {
			context.Transform = previousTransform;
			context.Target = previous;
			previous?.Dispose();
		}

		return Image.Wrap(target, width, height);
	}

	private static Matrix5x4 Filter(float brightness, float saturation) {
		const float Red = 0.2126f;
		const float Green = 0.7152f;
		const float Blue = 0.0722f;

		float inverse = 1f - saturation;
		float b = brightness;

		return new Matrix5x4(
			((inverse * Red) + saturation) * b, inverse * Red * b, inverse * Red * b, 0f,
			inverse * Green * b, ((inverse * Green) + saturation) * b, inverse * Green * b, 0f,
			inverse * Blue * b, inverse * Blue * b, ((inverse * Blue) + saturation) * b, 0f,
			0f, 0f, 0f, 1f,
			0f, 0f, 0f, 0f);
	}

	public static unsafe Color? ExtractSeed(string filePath) {
		try {
			using Vortice.WIC.IWICImagingFactory factory = new();
			using Vortice.WIC.IWICBitmapDecoder decoder = factory.CreateDecoderFromFileName(filePath, FileAccess.Read, Vortice.WIC.DecodeOptions.CacheOnLoad);
			using Vortice.WIC.IWICBitmapFrameDecode frame = decoder.GetFrame(0);
			using Vortice.WIC.IWICBitmapScaler scaler = factory.CreateBitmapScaler();
			scaler.Initialize(frame, 32, 32, Vortice.WIC.BitmapInterpolationMode.Fant);
			using Vortice.WIC.IWICFormatConverter converter = factory.CreateFormatConverter();
			converter.Initialize(scaler, Vortice.WIC.PixelFormat.Format32bppBGRA, Vortice.WIC.BitmapDitherType.None, null, 0d, Vortice.WIC.BitmapPaletteType.Custom);

			const int Size = 32 * 32 * 4;
			byte* pixels = stackalloc byte[Size];
			converter.CopyPixels(32u * 4u, (uint)Size, (nint)pixels);

			Span<float> weights = stackalloc float[36];
			Span<Vector3> sums = stackalloc Vector3[36];
			weights.Clear();
			sums.Clear();

			for (int i = 0; i < Size; i += 4) {
				Color color = Color.FromBytes(pixels[i + 2], pixels[i + 1], pixels[i]);
				Palette.Oklch lch = Palette.ToOklch(color);

				if (lch.L < 0.15f || lch.L > 0.97f) continue;

				int bin = Math.Clamp((int)(lch.H / 10f), 0, 35);
				float weight = lch.C * (1f - MathF.Abs(lch.L - 0.6f));
				weights[bin] += weight;
				sums[bin] += new Vector3(color.R, color.G, color.B) * weight;
			}

			int best = 0;

			for (int bin = 1; bin < 36; bin++) {
				if (weights[bin] > weights[best]) best = bin;
			}

			if (weights[best] <= 0.001f) return null;

			Vector3 average = sums[best] / weights[best];
			return new Color(average.X, average.Y, average.Z);
		}
		catch (Exception exception) when (exception is SharpGen.Runtime.SharpGenException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) {
			return null;
		}
	}
}
