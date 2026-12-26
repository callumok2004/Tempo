namespace Tempo.Protocol.Pathfinder;

public static class ArtistRefs
{
	public static (string[] Uris, string[] Names) Read(Listing<ArtistRef>? artists) {
		if (artists?.Items is not { Length: > 0 } items) return ([], []);

		int count = 0;

		foreach (ArtistRef? artist in items)
			if (artist?.Profile?.Name is not null) count++;

		string[] uris = new string[count];
		string[] names = new string[count];
		int at = 0;

		foreach (ArtistRef? artist in items) {
			if (artist?.Profile?.Name is not { } name) continue;

			uris[at] = artist.Uri ?? string.Empty;
			names[at++] = name;
		}

		return (uris, names);
	}
}
