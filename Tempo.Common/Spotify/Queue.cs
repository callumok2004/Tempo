namespace Tempo.Common.Spotify;

public enum QueueSource : byte
{
	Context,
	Queue,
	Autoplay,
}

public sealed record QueueItem(TrackInfo Track, string Uid, QueueSource Source, string? QueuedBy);

public sealed record QueueTrack(string Uid, string Uri, string Provider, Dictionary<string, string> Metadata)
{
	public const string QueueProvider = "queue";

	public bool IsQueued => Provider == QueueProvider;

	public string? QueuedBy => Metadata.GetValueOrDefault("queued_by") is { Length: > 0 } user ? user : null;

	public QueueTrack AsQueued() => this with { Provider = QueueProvider, Metadata = new Dictionary<string, string>(Metadata) { ["is_queued"] = "true" } };
}

public sealed record PlayerQueue(string Revision, string? ContextDescription, string? CurrentProvider, QueueTrack[] Next)
{
	public static readonly PlayerQueue Empty = new(string.Empty, null, null, []);
}
