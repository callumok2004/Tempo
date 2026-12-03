using System.Security.Cryptography;
using System.Text;

using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Core;

namespace Tempo.Shell.Services;

public static class Images
{
	private const int Capacity = 256;

	private sealed class Entry
	{
		public IImage? Image;
		public bool Loading;
		public bool Failed;
		public long Used;
		public readonly List<Panel> Waiting = [];
	}

	private static readonly HttpClient Http = new();
	private static readonly Dictionary<(string Url, int Size), Entry> Cache = [];
	private const long IdleMs = 10_000;
	private const long TrimIntervalMs = 1_000;

	private static readonly List<(string, int)> Evicting = [];
	private static long _lastTrim;

	private static string DiskDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tempo", "images");

	public static IImage? Get(string? url, int size, Panel requester) {
		if (url is null) return null;

		(string, int) key = (url, Bucket(size));

		if (!Cache.TryGetValue(key, out Entry? entry)) {
			entry = new Entry();
			Cache[key] = entry;
			Trim();
		}

		entry.Used = Environment.TickCount64;

		if (entry.Image is not null || entry.Failed) return entry.Image;

		if (!entry.Waiting.Contains(requester)) entry.Waiting.Add(requester);

		if (!entry.Loading) {
			entry.Loading = true;
			_ = LoadAsync(url, key.Item2, entry);
		}

		return null;
	}

	public static void Draw(IPainter painter, string? url, float x, float y, float width, float height, float radius, Panel requester) {
		IImage? image = Get(url, (int)MathF.Ceiling(MathF.Max(width, height)), requester);

		if (image is null) {
			painter.FillRoundedRectangle(x, y, width, height, radius, Theming.Theme.ButtonSecondaryBackground);
			return;
		}

		float imageWidth = MathF.Max(1f, image.GetWidth());
		float imageHeight = MathF.Max(1f, image.GetHeight());
		float fill = MathF.Max(width / imageWidth, height / imageHeight);
		float drawWidth = imageWidth * fill;
		float drawHeight = imageHeight * fill;
		float drawX = x + ((width - drawWidth) / 2f);
		float drawY = y + ((height - drawHeight) * (height < width ? 0.3f : 0.5f));

		if (radius > 0f) painter.PushRoundedClip(x, y, width, height, radius);
		else painter.PushClip(x, y, width, height);

		painter.DrawImage(image, drawX, drawY, drawWidth, drawHeight, false);

		if (radius > 0f) painter.PopRoundedClip();
		else painter.PopClip();
	}

	private static int Bucket(int size) => size <= 64 ? 64 : size <= 160 ? 160 : size <= 320 ? 320 : size <= 640 ? 640 : size <= 960 ? 960 : size <= 1280 ? 1280 : 1600;

	public static async Task<byte[]?> GetBytesAsync(string url) {
		try {
			string path = Path.Combine(DiskDirectory, Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(url))));

			if (File.Exists(path)) return await File.ReadAllBytesAsync(path);

			byte[] data = await Http.GetByteArrayAsync(url);
			Directory.CreateDirectory(DiskDirectory);
			await File.WriteAllBytesAsync(path, data);
			return data;
		}
		catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException) {
			Log.Write($"Image {url} failed: {exception.Message}");
			return null;
		}
	}

	private static async Task LoadAsync(string url, int size, Entry entry) {
		byte[]? data = await GetBytesAsync(url);

		Host.Post(() => {
			entry.Loading = false;
			entry.Image = data is null ? null : Renders.DecodeImage(data, size);
			entry.Failed = entry.Image is null;

			foreach (Panel panel in entry.Waiting) panel.Repaint();

			entry.Waiting.Clear();
		});
	}

	private static void Trim() {
		long now = Environment.TickCount64;

		if (Cache.Count <= Capacity || now - _lastTrim < TrimIntervalMs) return;

		_lastTrim = now;
		Evicting.Clear();

		foreach (KeyValuePair<(string, int), Entry> pair in Cache) {
			if (!pair.Value.Loading && now - pair.Value.Used > IdleMs) Evicting.Add(pair.Key);
		}

		foreach ((string, int) key in Evicting) {
			if (Cache.Remove(key, out Entry? entry) && entry.Image is { } image) Renders.ReleaseImage(image);
		}
	}
}
