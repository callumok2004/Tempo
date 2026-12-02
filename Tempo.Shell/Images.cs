using System.Security.Cryptography;
using System.Text;

using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Core;

namespace Tempo.Shell;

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
	private static long _clock;

	private static string DiskDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tempo", "images");

	public static IImage? Get(string? url, int size, Panel requester) {
		if (url is null) return null;

		(string, int) key = (url, Bucket(size));

		if (!Cache.TryGetValue(key, out Entry? entry)) {
			entry = new Entry();
			Cache[key] = entry;
			Trim();
		}

		entry.Used = ++_clock;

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

		if (radius > 0f) painter.PushRoundedClip(x, y, width, height, radius);

		painter.DrawImage(image, x, y, width, height, false);

		if (radius > 0f) painter.PopRoundedClip();
	}

	private static int Bucket(int size) => size <= 64 ? 64 : size <= 160 ? 160 : size <= 320 ? 320 : 640;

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
		if (Cache.Count <= Capacity) return;

		foreach (KeyValuePair<(string, int), Entry> oldest in Cache.Where(pair => !pair.Value.Loading).OrderBy(pair => pair.Value.Used).Take(Cache.Count - Capacity).ToArray()) {
			if (oldest.Value.Image is { } image) Renders.ReleaseImage(image);

			Cache.Remove(oldest.Key);
		}
	}
}
