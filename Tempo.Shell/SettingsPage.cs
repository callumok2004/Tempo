using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Theming;

namespace Tempo.Shell;

public sealed class SettingsPage : CardPanel
{
	private const float Padding = 32f;
	private const float RowHeight = 56f;
	private const float SectionGap = 40f;
	private const float ToggleWidth = 40f;
	private const float ToggleHeight = 22f;
	private const float SliderWidth = 220f;

	private enum Hit : byte
	{
		None,
		Crossfade,
		CrossfadeSlider,
		Gapless,
		Normalize,
		Quality,
	}

	private readonly List<(Hit Kind, int Band, float X, float Y, float W, float H)> _targets = [];
	private Hit _drag;
	private int _dragBand;
	private float _scroll;

	public SettingsPage() : base(string.Empty) { }

	private static AudioSettings Current => Player.GetAudioSettings();

	public override bool OnMousePressed(MouseButton button, float x, float y) {
		if (button != MouseButton.Left) return false;

		foreach ((Hit kind, int band, float tx, float ty, float tw, float th) in _targets) {
			if (x < tx || x > tx + tw || y < ty || y > ty + th) continue;

			switch (kind) {
				case Hit.Crossfade:
					Apply(Current with { Crossfade = !Current.Crossfade });
					return true;
				case Hit.Gapless:
					Apply(Current with { Gapless = !Current.Gapless });
					return true;
				case Hit.Normalize:
					Apply(Current with { Normalize = !Current.Normalize });
					return true;
				case Hit.Quality:
					Apply(Current with { Quality = band });
					return true;
				case Hit.CrossfadeSlider:
					_drag = kind;
					_dragBand = band;
					Ui?.SetMouseCapture(this);
					Drag(x, y);
					return true;
			}
		}

		return false;
	}

	public override void OnCursorMoved(float x, float y) {
		if (_drag != Hit.None) Drag(x, y);
	}

	public override bool OnMouseReleased(MouseButton button, float x, float y) {
		if (_drag == Hit.None) return false;

		Drag(x, y);
		_drag = Hit.None;
		Ui?.SetMouseCapture(null);
		return true;
	}

	public override bool OnMouseWheeled(int delta, float x, float y) {
		_scroll = MathF.Max(0f, _scroll - (delta / 120f * 60f * Scale));
		Repaint();
		return true;
	}

	private void Drag(float x, float y) {
		foreach ((Hit kind, int band, float tx, float ty, float tw, float th) in _targets) {
			if (kind != _drag || band != _dragBand) continue;

			if (kind == Hit.CrossfadeSlider) {
				int seconds = (int)MathF.Round(Math.Clamp((x - tx) / tw, 0f, 1f) * 12f);

				if (seconds != Current.CrossfadeSeconds) Apply(Current with { CrossfadeSeconds = seconds });
			}

			return;
		}
	}

	private void Apply(AudioSettings settings) {
		Player.SetAudioSettings(settings);
		Repaint();
	}

	public override void Paint(IPainter painter) {
		float scale = Scale;
		float left = Padding * scale;
		float right = Wide - (Padding * scale);
		float y = (24f * scale) - _scroll;
		AudioSettings audio = Current;

		_targets.Clear();
		painter.PushClip(ScreenX, ScreenY, Wide, Tall);

		Draw.Text(painter, painter.GetUi(32f, strong: true), "Settings", ScreenX + left, ScreenY + y, 48f * scale, Theme.Foreground);
		y += 72f * scale;

		y = Section(painter, "Audio quality", y);
		y = Row(painter, "Streaming quality", Player.GetQuality() is { } quality ? $"Now playing: {quality}" : "Quality used for streaming.", y, null, false);
		y = QualityChips(painter, audio, y);
		y += SectionGap * scale;

		y = Section(painter, "Playback", y);
		y = Row(painter, "Crossfade songs", "Blend the end of one song into the next.", y, Hit.Crossfade, audio.Crossfade);

		if (audio.Crossfade) {
			float sliderX = right - (SliderWidth * scale) - (48f * scale);
			float centre = y + (RowHeight * scale / 2f);
			ITextFont small = painter.GetUi(12f);
			Draw.Text(painter, small, "0 s", ScreenX + sliderX - small.Measure("0 s") - (8f * scale), ScreenY + y, RowHeight * scale, Theme.DescriptionForeground);
			HorizontalSlider(painter, ScreenX + sliderX, ScreenY + centre, SliderWidth * scale, audio.CrossfadeSeconds / 12f, scale);
			Draw.Text(painter, small, $"{audio.CrossfadeSeconds} s", ScreenX + sliderX + (SliderWidth * scale) + (12f * scale), ScreenY + y, RowHeight * scale, Theme.Foreground);
			_targets.Add((Hit.CrossfadeSlider, 0, sliderX - (6f * scale), centre - (10f * scale), (SliderWidth + 12f) * scale, 20f * scale));
			y += RowHeight * scale;
		}

		y = Row(painter, "Automix / gapless playback", "Play songs back to back with no silence in between.", y, Hit.Gapless, audio.Gapless);
		y = Row(painter, "Normalize volume", "Set the same volume level for all songs.", y, Hit.Normalize, audio.Normalize);
		y += SectionGap * scale;


		painter.PopClip();
	}

	private float QualityChips(IPainter painter, AudioSettings audio, float y) {
		float scale = Scale;
		float x = Padding * scale;
		float height = 32f * scale;
		ITextFont font = painter.GetUi(13f);

		for (int i = 1; i < AudioSettings.QualityNames.Length; i++) {
			string name = AudioSettings.QualityNames[i];
			float width = font.Measure(name) + (28f * scale);
			bool selected = audio.Quality == i;

			painter.FillRoundedRectangle(ScreenX + x, ScreenY + y, width, height, height / 2f, selected ? Theme.Accent : Theme.ButtonSecondaryBackground);
			Draw.Text(painter, font, name, ScreenX + x + (14f * scale), ScreenY + y, height, selected ? Theme.ButtonForeground : Theme.Foreground);
			_targets.Add((Hit.Quality, i, x, y, width, height));
			x += width + (8f * scale);
		}

		return y + height + (8f * scale);
	}

	private float Section(IPainter painter, string title, float y) {
		Draw.Text(painter, painter.GetUi(20f, strong: true), title, ScreenX + (Padding * Scale), ScreenY + y, 36f * Scale, Theme.Foreground);
		return y + (40f * Scale);
	}

	private float Row(IPainter painter, string title, string description, float y, Hit? toggle, bool on) {
		float scale = Scale;
		float height = RowHeight * scale;
		float left = ScreenX + (Padding * scale);

		Draw.Text(painter, painter.GetUi(14f), title, left, ScreenY + y + (6f * scale), 22f * scale, Theme.Foreground);
		Draw.Text(painter, painter.GetUi(12f), description, left, ScreenY + y + (28f * scale), 20f * scale, Theme.DescriptionForeground);

		if (toggle is { } kind) {
			float width = ToggleWidth * scale;
			float tall = ToggleHeight * scale;
			float x = Wide - (Padding * scale) - width;
			float top = y + ((height - tall) / 2f);

			painter.FillRoundedRectangle(ScreenX + x, ScreenY + top, width, tall, tall / 2f, on ? Theme.Accent : Theme.SliderTrack);
			painter.FillCircle(ScreenX + x + (on ? width - (tall / 2f) : tall / 2f), ScreenY + top + (tall / 2f), (tall / 2f) - (3f * scale), on ? Theme.ButtonForeground : Theme.Foreground);
			_targets.Add((kind, 0, x, top, width, tall));
		}

		return y + height;
	}

	private static void HorizontalSlider(IPainter painter, float x, float centreY, float width, float value, float scale) {
		float height = 6f * scale;
		painter.FillRoundedRectangle(x, centreY - (height / 2f), width, height, height / 2f, Theme.SliderTrack);
		painter.FillRoundedRectangle(x, centreY - (height / 2f), MathF.Max(height, width * value), height, height / 2f, Theme.Accent);
		painter.FillCircle(x + (width * value), centreY, 7f * scale, Theme.Foreground);
	}
}
