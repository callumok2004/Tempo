using System.Text.Json;

using Tempo.Common.Spotify;
using Tempo.Core;

namespace Tempo.Shell;

public static class SearchHistory
{
	private const int Limit = 20;

	private static List<Entity>? _entries;

	private static string FilePath => Path.Combine(UserData.Directory, "search-history-v2.json");

	public static IReadOnlyList<Entity> Entries => _entries ??= Load();

	public static void Used(string? query, Entity entity) {
		List<Entity> entries = _entries ??= Load();

		if (entity.Kind != EntityKind.Query && query is { Length: > 0 } phrase && !string.Equals(phrase.Trim(), entity.Name, StringComparison.OrdinalIgnoreCase)) Push(entries, new Entity(EntityKind.Query, string.Empty, phrase.Trim(), string.Empty, null, TimeSpan.Zero));

		Push(entries, entity);

		if (entries.Count > Limit) entries.RemoveRange(Limit, entries.Count - Limit);

		Save(entries);
	}

	public static void Remove(Entity entry) {
		List<Entity> entries = _entries ??= Load();

		if (entries.Remove(entry)) Save(entries);
	}

	public static void Clear() {
		List<Entity> entries = _entries ??= Load();
		entries.Clear();
		Save(entries);
	}

	private static void Push(List<Entity> entries, Entity entry) {
		entries.RemoveAll(existing => entry.Kind == EntityKind.Query ? existing.Kind == EntityKind.Query && string.Equals(existing.Name, entry.Name, StringComparison.OrdinalIgnoreCase) : existing.Uri == entry.Uri);
		entries.Insert(0, entry);
	}

	private static List<Entity> Load() {
		try {
			if (File.Exists(FilePath) && JsonSerializer.Deserialize(File.ReadAllText(FilePath), ShellJson.Default.ListEntity) is { } loaded) return loaded;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) {
		}

		return [];
	}

	private static void Save(List<Entity> entries) {
		try {
			File.WriteAllText(FilePath, JsonSerializer.Serialize(entries, ShellJson.Default.ListEntity));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
		}
	}
}
