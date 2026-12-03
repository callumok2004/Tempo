using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Pages;

public sealed class SettingsPage : ScrollPage
{
	private const float Padding = 32f;
	private const float RowHeight = 56f;
	private const float SectionGap = 40f;
	private const float SliderWidth = 220f;
	private const int MaxCrossfade = 12;

	private readonly Switch _crossfade = new();
	private readonly Switch _gapless = new();
	private readonly Switch _normalize = new();
	private readonly Slider _crossfadeSeconds = new() { Live = true, BarHeight = 6f, BarRadius = 3f };
	private readonly PillButton _getKey = new("Get a key", static () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://developer.spotify.com/dashboard/soloist") { UseShellExecute = true }), primary: true);
	private readonly List<PillButton> _qualities = [];

	private readonly TextEntry _key = new() {
		Pill = true,
		FontSize = 13f,
		Placeholder = "Paste your Soloist key and press Enter",
	};

	private string? _keyStatus;

	public SettingsPage() {
		AddChild(_key);
		AddChild(_getKey);
		AddChild(_crossfade);
		AddChild(_crossfadeSeconds);
		AddChild(_gapless);
		AddChild(_normalize);
		_crossfade.Changed = on => Apply(Current with { Crossfade = on });
		_gapless.Changed = on => Apply(Current with { Gapless = on });
		_normalize.Changed = on => Apply(Current with { Normalize = on });
		_crossfadeSeconds.Source = static () => Current.CrossfadeSeconds / (float)MaxCrossfade;
		_crossfadeSeconds.Changing = SetCrossfade;
		_crossfadeSeconds.Changed = SetCrossfade;

		for (int i = 1; i < AudioSettings.QualityNames.Length; i++) {
			int quality = i;
			PillButton chip = new(AudioSettings.QualityNames[i], () => Apply(Current with { Quality = quality })) { Font = FontRole.Ui };
			_qualities.Add(chip);
			AddChild(chip);
		}

		_key.Submitted = () => {
			string key = _key.GetString().Trim();

			if (key.Length == 0) return;

			Player.SetKey(key);
			_key.SetText(string.Empty);
			_keyStatus = "Key saved. Starting playback...";
			Refresh();
		};
	}

	protected override float WheelStep => 60f;

	private static AudioSettings Current => Player.GetAudioSettings();

	private void SetCrossfade(float value) {
		int seconds = (int)MathF.Round(value * MaxCrossfade);

		if (seconds != Current.CrossfadeSeconds) Apply(Current with { CrossfadeSeconds = seconds });
	}

	private void Apply(AudioSettings settings) {
		Player.SetAudioSettings(settings);
		Refresh();
	}

	protected override float Arrange(float top) {
		Canvas painter = Canvas;
		float scale = Scale;
		float left = Padding * scale;
		float right = Wide - (Padding * scale);
		float y = top + (24f * scale);
		AudioSettings audio = Current;

		painter.Text(painter.GetUi(32f, strong: true), "Settings", left, y, 48f * scale, Theme.Foreground);
		y += 72f * scale;

		y = Section(painter, "Playback", y);
		string keyDescription = _keyStatus ?? (Player.HasKey() ? "A Soloist key is saved on this PC. Paste a new one to replace it." : "Playback needs a Soloist key from developer.spotify.com/dashboard/soloist. It is stored encrypted on this PC.");
		y = Row(painter, "Soloist key", keyDescription, y, null, false);
		float entryHeight = 36f * scale;
		float entryWidth = MathF.Min(right - left - (140f * scale), 480f * scale);
		_key.SetBounds(left, y, entryWidth, entryHeight);
		_getKey.Place(left + entryWidth + (12f * scale), y, entryHeight);
		y += entryHeight + (SectionGap * scale);

		y = Section(painter, "Audio quality", y);
		y = Row(painter, "Streaming quality", Player.GetQuality() is { } quality ? $"Now playing: {quality}" : "Quality used for streaming.", y, null, false);
		y = QualityChips(audio, y);
		y += SectionGap * scale;

		y = Section(painter, "Playback", y);
		y = Row(painter, "Crossfade songs", "Blend the end of one song into the next.", y, _crossfade, audio.Crossfade);

		_crossfadeSeconds.Visible = audio.Crossfade;

		if (audio.Crossfade) {
			float sliderX = right - (SliderWidth * scale) - (48f * scale);
			ITextFont small = painter.GetUi(12f);
			float hit = 20f * scale;
			painter.Text(small, "0 s", sliderX - small.Measure("0 s") - (8f * scale), y, RowHeight * scale, Theme.DescriptionForeground);

			_crossfadeSeconds.SetBounds(sliderX - (6f * scale), y + (((RowHeight * scale) - hit) / 2f), (SliderWidth + 12f) * scale, hit);
			painter.Text(small, $"{audio.CrossfadeSeconds} s", sliderX + (SliderWidth * scale) + (12f * scale), y, RowHeight * scale, Theme.Foreground);
			y += RowHeight * scale;
		}

		y = Row(painter, "Automix / gapless playback", "Play songs back to back with no silence in between.", y, _gapless, audio.Gapless);
		y = Row(painter, "Normalize volume", "Set the same volume level for all songs.", y, _normalize, audio.Normalize);
		return y + (SectionGap * scale);
	}

	private float QualityChips(AudioSettings audio, float y) {
		float scale = Scale;
		float x = Padding * scale;
		float height = 32f * scale;

		for (int i = 0; i < _qualities.Count; i++) {
			_qualities[i].Primary = audio.Quality == i + 1;
			x += _qualities[i].Place(x, y, height) + (8f * scale);
		}

		return y + height + (8f * scale);
	}

	private float Section(Canvas painter, string title, float y) {
		painter.Text(painter.GetUi(20f, strong: true), title, (Padding * Scale), y, 36f * Scale, Theme.Foreground);
		return y + (40f * Scale);
	}

	private float Row(Canvas painter, string title, string description, float y, Switch? toggle, bool on) {
		float scale = Scale;
		float height = RowHeight * scale;
		float left = (Padding * scale);

		painter.Text(painter.GetUi(14f), title, left, y + (6f * scale), 22f * scale, Theme.Foreground);
		painter.Text(painter.GetUi(12f), description, left, y + (28f * scale), 20f * scale, Theme.DescriptionForeground);

		if (toggle is not null) {
			toggle.Checked = on;
			toggle.SetBounds(Wide - (Padding * scale) - (Switch.Width * scale), y, Switch.Width * scale, height);
		}

		return y + height;
	}
}
