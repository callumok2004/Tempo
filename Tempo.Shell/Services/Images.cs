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

	private static readonly string DiskDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tempo", "images") + Path.DirectorySeparatorChar;
	private static readonly Dictionary<string, Task<string?>> Downloads = [];
	private static readonly List<(string Url, int Size, long Used)> Evicting = [];
	private static int _pruned;
	private static long _lastTrim;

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
			Load(url, key.Item2, entry);
		}

		return null;
	}

	private static void Load(string url, int size, Entry entry) => _ = Task.Run(() => LoadAsync(url, size, entry));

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

	public static ValueTask<string?> GetPathAsync(string url) {
		if (Interlocked.Exchange(ref _pruned, 1) == 0) _ = Task.Run(PruneDisk);

		string path = PathFor(url);
		return IsCached(path) ? new ValueTask<string?>(path) : new ValueTask<string?>(Download(url, path));
	}

	private static string PathFor(string url) {
		int limit = Encoding.UTF8.GetMaxByteCount(url.Length);
		Span<byte> utf8 = limit <= 1024 ? stackalloc byte[1024] : new byte[limit];
		Span<byte> hash = stackalloc byte[SHA1.HashSizeInBytes];
		Span<char> name = stackalloc char[SHA1.HashSizeInBytes * 2];
		SHA1.HashData(utf8[..Encoding.UTF8.GetBytes(url, utf8)], hash);
		Convert.TryToHexStringLower(hash, name, out _);
		return string.Concat(DiskDirectory, name);
	}

	private static bool IsCached(string path) {
		try {
			FileInfo file = new(path);

			if (!file.Exists || file.Length == 0) return false;

			if (DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromDays(1)) file.LastWriteTimeUtc = DateTime.UtcNow;

			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			return File.Exists(path);
		}
	}

	private static Task<string?> Download(string url, string path) {
		lock (Downloads) {
			if (Downloads.TryGetValue(url, out Task<string?>? running)) return running;

			return Downloads[url] = Task.Run(() => DownloadAsync(url, path));
		}
	}

	private static async Task<string?> DownloadAsync(string url, string path) {
		string partial = $"{path}.{Environment.ProcessId}.tmp";

		try {
			Directory.CreateDirectory(DiskDirectory);
			using CancellationTokenSource timeout = new(Http.Timeout);
			using HttpResponseMessage response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
			response.EnsureSuccessStatusCode();

			await using (FileStream file = new(partial, FileMode.Create, FileAccess.Write, FileShare.None, 0, FileOptions.Asynchronous)) await response.Content.CopyToAsync(file, timeout.Token);

			if (!IsCached(path)) File.Move(partial, path, overwrite: true);

			return path;
		}
		catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException or UriFormatException or NotSupportedException) {
			Log.Write($"Image {url} failed: {exception.Message}");
			return null;
		}
		finally {
			Discard(partial);

			lock (Downloads) Downloads.Remove(url);
		}
	}

	private static void Discard(string partial) {
		try {
			File.Delete(partial);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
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
		string? path = await GetPathAsync(url);
		IDecodedImage? decoded = path is null ? null : Renders.DecodeImage(path, size);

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
