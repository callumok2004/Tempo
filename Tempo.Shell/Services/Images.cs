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
		public long FailedAt;
		public long Used;
		public readonly List<Panel> Waiting = [];
	}

	private static readonly HttpClient Http = new();
	private static readonly Dictionary<(string Url, int Size), Entry> Cache = [];
	private const long IdleMs = 10_000;
	private const long TrimIntervalMs = 1_000;

	private const long RetryMs = 30_000;
	private const long DiskLimit = 512L << 20;
	private const long DiskTarget = 384L << 20;

	private static readonly Dictionary<string, Task<byte[]?>> Downloads = [];
	private static readonly List<(string Url, int Size, long Used)> Evicting = [];
	private static int _pruned;
	private static long _lastTrim;

	private static string DiskDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tempo", "images");

	public static IImage? Get(string? url, int size, Panel requester) {
		if (string.IsNullOrEmpty(url)) return null;

		(string, int) key = (url, Bucket(size));

		if (!Cache.TryGetValue(key, out Entry? entry)) {
			entry = new Entry();
			Cache[key] = entry;
			Trim();
		}

		entry.Used = Environment.TickCount64;

		if (entry.Image is not null) return entry.Image;

		if (entry.FailedAt != 0 && entry.Used - entry.FailedAt < RetryMs) return null;

		if (!entry.Waiting.Contains(requester)) entry.Waiting.Add(requester);

		if (!entry.Loading) {
			entry.Loading = true;
			_ = Task.Run(() => LoadAsync(url, key.Item2, entry));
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

		if (radius > 0f) {
			painter.DrawRoundedImage(image, x, y, width, height, radius, drawX, drawY, drawWidth, drawHeight);
			return;
		}

		painter.PushClip(x, y, width, height);
		painter.DrawImage(image, drawX, drawY, drawWidth, drawHeight, false);
		painter.PopClip();
	}

	private static int Bucket(int size) => size <= 64 ? 64 : size <= 160 ? 160 : size <= 320 ? 320 : size <= 640 ? 640 : size <= 960 ? 960 : size <= 1280 ? 1280 : 1600;

	public static Task<byte[]?> GetBytesAsync(string url) {
		if (Interlocked.Exchange(ref _pruned, 1) == 0) _ = Task.Run(PruneDisk);

		lock (Downloads) {
			if (Downloads.TryGetValue(url, out Task<byte[]?>? running)) return running;

			return Downloads[url] = Task.Run(() => FetchAsync(url));
		}
	}

	private static async Task<byte[]?> FetchAsync(string url) {
		try {
			string path = Path.Combine(DiskDirectory, Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(url))));

			if (await ReadDiskAsync(path) is { Length: > 0 } cached) return cached;

			byte[] data = await Http.GetByteArrayAsync(url);
			await WriteDiskAsync(path, data);
			return data;
		}
		catch (Exception exception) when (exception is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or UriFormatException or NotSupportedException) {
			Log.Write($"Image {url} failed: {exception.Message}");
			return null;
		}
		finally {
			lock (Downloads) Downloads.Remove(url);
		}
	}

	private static async Task<byte[]?> ReadDiskAsync(string path) {
		try {
			if (!File.Exists(path)) return null;

			byte[] data = await File.ReadAllBytesAsync(path);

			if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(1)) File.SetLastWriteTimeUtc(path, DateTime.UtcNow);

			return data;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			return null;
		}
	}

	private static async Task WriteDiskAsync(string path, byte[] data) {
		try {
			Directory.CreateDirectory(DiskDirectory);
			string partial = path + ".tmp";
			await File.WriteAllBytesAsync(partial, data);
			File.Move(partial, path, overwrite: true);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			Log.Write($"Image cache write failed: {exception.Message}");
		}
	}

	private static void PruneDisk() {
		try {
			if (!Directory.Exists(DiskDirectory)) return;

			FileInfo[] files = new DirectoryInfo(DiskDirectory).GetFiles();
			long total = files.Sum(static file => file.Length);

			if (total <= DiskLimit) return;

			Array.Sort(files, static (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));

			foreach (FileInfo file in files) {
				if (total <= DiskTarget) return;

				total -= file.Length;
				file.Delete();
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			Log.Write($"Image cache prune failed: {exception.Message}");
		}
	}

	private static async Task LoadAsync(string url, int size, Entry entry) {
		byte[]? data = await GetBytesAsync(url);
		IDecodedImage? decoded = data is null ? null : Renders.DecodeImage(data, size);

		Host.Post(() => {
			entry.Loading = false;
			entry.Image = decoded is null ? null : Renders.CreateImage(decoded);
			entry.FailedAt = entry.Image is null ? Environment.TickCount64 : 0;
			decoded?.Dispose();

			foreach (Panel panel in entry.Waiting) panel.Repaint();

			entry.Waiting.Clear();
		});
	}

	public static void Reset() {
		foreach (Entry entry in Cache.Values) {
			if (entry.Image is { } image) Renders.ReleaseImage(image);

			entry.Image = null;
			entry.FailedAt = 0;
		}
	}

	private static void Trim() {
		long now = Environment.TickCount64;

		if (Cache.Count <= Capacity || now - _lastTrim < TrimIntervalMs) return;

		_lastTrim = now;
		Evicting.Clear();

		foreach (((string url, int size), Entry entry) in Cache) {
			if (!entry.Loading && now - entry.Used > IdleMs) Evicting.Add((url, size, entry.Used));
		}

		Evicting.Sort(static (a, b) => a.Used.CompareTo(b.Used));

		foreach ((string url, int size, _) in Evicting) {
			if (Cache.Count <= Capacity) return;

			if (Cache.Remove((url, size), out Entry? entry) && entry.Image is { } image) Renders.ReleaseImage(image);
		}
	}
}
