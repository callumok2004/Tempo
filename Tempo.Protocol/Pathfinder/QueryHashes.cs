using System.Text.Json;
using System.Text.RegularExpressions;

using Tempo.Core;

namespace Tempo.Protocol.Pathfinder;

public sealed partial class QueryHashes(HttpClient http)
{
	private const string WebPlayer = "https://open.spotify.com/";
	private const string BuildRoot = "https://open.spotifycdn.com/cdn/build/web-player/";
	private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36";
	private static readonly string[] Chunks = ["xpui-routes-search", "xpui-routes-playlist", "xpui-routes-artist", "xpui-routes-album", "xpui-routes-profile", "browse-v2"];

	private static string CachePath => Path.Combine(UserData.Directory, "pathfinder.json");

	private const long RefreshIntervalMs = 300_000;

	private readonly SemaphoreSlim _refresh = new(1, 1);
	private long? _refreshed;
	private Dictionary<string, string>? _hashes;

	[GeneratedRegex("\"([A-Za-z0-9]+)\",\"(?:query|mutation)\",\"([0-9a-f]{64})\"")]
	private static partial Regex OperationPattern();

	[GeneratedRegex("""https://open\.spotifycdn\.com/cdn/build/web-player/web-player\.[0-9a-f]+\.js""")]
	private static partial Regex BundlePattern();

	public async Task<string> GetAsync(string operation, CancellationToken cancellation) {
		_hashes ??= LoadCache();

		if (_hashes.TryGetValue(operation, out string? hash)) return hash;

		await RefreshAsync(cancellation);

		return _hashes.TryGetValue(operation, out hash) ? hash : throw new InvalidOperationException($"Spotify web player has no '{operation}' query.");
	}

	public async Task RefreshAsync(CancellationToken cancellation) {
		await _refresh.WaitAsync(cancellation);

		try {
			if (_refreshed is { } last && Environment.TickCount64 - last < RefreshIntervalMs) return;

			Dictionary<string, string> hashes = [];

			string page = await GetStringAsync(WebPlayer, cancellation);
			Match bundle = BundlePattern().Match(page);

			if (!bundle.Success) throw new InvalidDataException("Could not find the Spotify web player bundle.");

			string main = await GetStringAsync(bundle.Value, cancellation);
			Collect(main, hashes);

			foreach (string chunk in Chunks) {
				Match id = Regex.Match(main, $"(\\d+):\x22{Regex.Escape(chunk)}\x22");

				if (!id.Success) continue;

				Match version = Regex.Match(main, $"[,{{]{id.Groups[1].Value}:\x22([0-9a-f]{{8}})\x22");

				if (version.Success) Collect(await GetStringAsync($"{BuildRoot}{chunk}.{version.Groups[1].Value}.js", cancellation), hashes);
			}

			_hashes = hashes;
			_refreshed = Environment.TickCount64;
			Log.Write($"Pathfinder: scraped {hashes.Count} query hashes");

			try {
				File.WriteAllText(CachePath, JsonSerializer.Serialize(hashes, PathfinderJson.Default.DictionaryStringString));
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
			}
		}
		finally {
			_refresh.Release();
		}
	}

	private static void Collect(string script, Dictionary<string, string> hashes) {
		foreach (Match match in OperationPattern().Matches(script)) hashes[match.Groups[1].Value] = match.Groups[2].Value;
	}

	private async Task<string> GetStringAsync(string url, CancellationToken cancellation) {
		using HttpRequestMessage request = new(HttpMethod.Get, url);
		request.Headers.UserAgent.ParseAdd(UserAgent);

		using HttpResponseMessage response = await http.SendAsync(request, cancellation);
		response.EnsureSuccessStatusCode();
		return await response.Content.ReadAsStringAsync(cancellation);
	}

	private static Dictionary<string, string> LoadCache() {
		try {
			if (File.Exists(CachePath) && JsonSerializer.Deserialize(File.ReadAllBytes(CachePath), PathfinderJson.Default.DictionaryStringString) is { } cached) return cached;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) {
		}

		return [];
	}
}
