using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell.Controls;

public static class EntityRow
{
	public static string Describe(Entity entity) => entity.Kind switch {
		EntityKind.Track => $"Song • {entity.Subtitle}",
		EntityKind.Artist => "Artist",
		EntityKind.Album => $"Album • {entity.Subtitle}",
		EntityKind.Playlist => $"Playlist • {entity.Subtitle.Replace("By ", string.Empty, StringComparison.Ordinal)}",
		EntityKind.Podcast => $"Podcast • {entity.Subtitle}",
		EntityKind.Episode => $"Episode • {entity.Subtitle}",
		EntityKind.Profile => "Profile",
		EntityKind.Genre => "Genre",
		_ => string.Empty,
	};

	public static bool IsRound(EntityKind kind) => kind is EntityKind.Artist or EntityKind.Profile;

	public static void Art(IPainter painter, Panel owner, Entity entity, float x, float y, float size, bool hover) {
		float scale = Panel.Scale;
		float radius = IsRound(entity.Kind) ? size / 2f : 4f * scale;

		Images.Draw(painter, entity.ImageUrl, x, y, size, size, radius, owner);

		if (entity.ImageUrl is null) Draw.Icon(painter, entity.Kind == EntityKind.Artist ? "friends" : "library", x + (size / 2f), y + (size / 2f), size * 0.45f, Theme.DescriptionForeground);

		if (!hover) return;

		painter.FillRoundedRectangle(x, y, size, size, radius, new Color(0f, 0f, 0f, 0.5f));
		Draw.Icon(painter, Playback.IsPlaying(entity.Uri) ? "pause" : "play", x + (size / 2f), y + (size / 2f), size * 0.42f, Theme.Foreground);
	}

	public static void Paint(IPainter painter, Panel owner, Entity entity, float x, float y, float width, float height, float imageSize, bool hoverImage, bool hoverRow, Links? links = null) {
		float scale = Panel.Scale;

		if (entity.Kind == EntityKind.Query) {
			Draw.Icon(painter, "search", x + (imageSize / 2f), y + (height / 2f), 18f * scale, Theme.DescriptionForeground);
			painter.PushClip(x + imageSize + (12f * scale), y, width - imageSize - (12f * scale), height);
			Draw.Text(painter, painter.GetUi(14f, strong: true), entity.Name, x + imageSize + (12f * scale), y, height, Theme.Foreground);
			painter.PopClip();
			return;
		}

		Art(painter, owner, entity, x, y + ((height - imageSize) / 2f), imageSize, hoverImage);

		float textX = x + imageSize + (12f * scale);
		bool current = Playback.IsCurrent(entity.Uri);

		painter.PushClip(textX, y, MathF.Max(0f, x + width - textX), height);
		Draw.Text(painter, painter.GetUi(14f), entity.Name, textX, y + (height / 2f) - (20f * scale), 20f * scale, current ? Theme.Accent : Theme.Foreground);
		ITextFont small = painter.GetUi(12f);

		if (links is not null && entity.Kind == EntityKind.Track && entity.ArtistNames.Length > 0) {
			Draw.Text(painter, small, "Song • ", textX, y + (height / 2f), 20f * scale, Theme.DescriptionForeground);
			links.DrawList(painter, small, entity.ArtistNames, entity.ArtistUris, entity.Subtitle, textX + small.Measure("Song • "), y + (height / 2f), 20f * scale, Theme.DescriptionForeground);
		}
		else Draw.Text(painter, small, Describe(entity), textX, y + (height / 2f), 20f * scale, Theme.DescriptionForeground);
		painter.PopClip();
	}
}
