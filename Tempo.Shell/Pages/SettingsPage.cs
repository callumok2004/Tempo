using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Core;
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

	private readonly Switch _haEnabled = new();
	private readonly TextEntry _haUrl = new() { Pill = true, FontSize = 13f, Placeholder = "Track webhook URL" };
	private readonly TextEntry _haWebhook = new() { Pill = true, FontSize = 13f, Placeholder = "Volume webhook URL" };

	private bool _haLoaded;
	private string? _keyStatus;
	private readonly PillButton _clearCache;
	private long? _cacheSize;
	private bool _measuring;

	public SettingsPage() {
		_clearCache = new PillButton("Clear cache", ClearCache);
		AddChild(_clearCache);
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

		AddChild(_haEnabled);
		AddChild(_haUrl);
		AddChild(_haWebhook);
		_haEnabled.Changed = on => {
			Settings.Current.SetValue("homeAssistant.enabled", on);
			Refresh();
		};
		_haUrl.Submitted = _haUrl.FocusLost = () => Store("homeAssistant.trackWebhook", _haUrl);
		_haWebhook.Submitted = _haWebhook.FocusLost = () => Store("homeAssistant.volumeWebhook", _haWebhook);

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

	public void Activate() {
		if (!_measuring) _cacheSize = null;

		Refresh();
	}

	private static AudioSettings Current => Player.GetAudioSettings();

	private void SetCrossfade(float value) {
		int seconds = (int)MathF.Round(value * MaxCrossfade);

		if (seconds != Current.CrossfadeSeconds) Apply(Current with { CrossfadeSeconds = seconds });
	}

	private static void Store(string key, TextEntry entry) {
		string value = entry.GetString().Trim();
		Settings.Current.SetValue(key, value.Length == 0 ? null : value);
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
		y += SectionGap * scale;

		y = Section(painter, "Home Assistant", y);
		bool haOn = Settings.Current.GetBoolean("homeAssistant.enabled") ?? true;

		if (!_haLoaded) {
			_haLoaded = true;
			_haUrl.SetText(Settings.Current.GetString("homeAssistant.trackWebhook") ?? string.Empty);
			_haWebhook.SetText(Settings.Current.GetString("homeAssistant.volumeWebhook") ?? string.Empty);
		}

		y = Row(painter, "Webhook", "Send the track color and volume to a Home Assistant webhook.", y, _haEnabled, haOn);
		_haUrl.SetBounds(left, y, entryWidth, entryHeight);
		y += entryHeight + (8f * scale);
		_haWebhook.SetBounds(left, y, entryWidth, entryHeight);
		y += entryHeight + (SectionGap * scale);

		y = Section(painter, "Storage", y);

		if (_cacheSize is null && !_measuring) MeasureCache();

		y = Row(painter, "Cache", _cacheSize is { } size ? $"{FormatSize(size)} stored on this PC." : "Calculating...", y, null, false);
		float pill = 32f * scale;
		_clearCache.Enabled = _cacheSize is > 0;
		_clearCache.Place(right - _clearCache.Measure(), y - (RowHeight * scale) + (((RowHeight * scale) - pill) / 2f), pill);

		if (_cacheSize is not null) {
			ITextFont small = painter.GetUi(13f);
			float line = 24f * scale;

			for (int i = 0; i < _cacheParts.Length; i++) {
				if (_cacheParts[i] == 0) continue;

				string label = i < CacheParts.Length ? CacheParts[i].Name : "Other";
				string value = FormatSize(_cacheParts[i]);
				painter.Text(small, label, left + (16f * scale), y, line, Theme.DescriptionForeground);
				painter.Text(small, value, left + (160f * scale), y, line, Theme.Foreground);
				y += line;
			}
		}

		return y + (SectionGap * scale);
	}

	private static readonly (string Folder, string Name)[] CacheParts = [("images", "Artwork"), (Path.Combine("soloist", "cache"), "Audio"), (Path.Combine("soloist", "data"), "Player data")];

	private long[] _cacheParts = [];

	private static readonly string CacheDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tempo");

	private static readonly EnumerationOptions CacheFiles = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };

	private void MeasureCache() {
		_measuring = true;

		_ = Task.Run(() => {
			long size = 0;
			long[] parts = new long[CacheParts.Length + 1];

			try {
				foreach (FileInfo file in new DirectoryInfo(CacheDirectory).EnumerateFiles("*", CacheFiles)) {
					size += file.Length;
					string relative = Path.GetRelativePath(CacheDirectory, file.FullName);
					int part = Array.FindIndex(CacheParts, entry => relative.StartsWith(entry.Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
					parts[part < 0 ? CacheParts.Length : part] += file.Length;
				}
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
				Log.Write($"Cache size: {exception.Message}");
			}

			Host.Post(() => {
				_cacheParts = parts;
				_cacheSize = size;
				_measuring = false;
				Refresh();
			});
		});
	}

	private void ClearCache() {
		_cacheSize = null;
		_measuring = true;
		Refresh();

		_ = Task.Run(() => {
			foreach (string folder in (ReadOnlySpan<string>)["images", Path.Combine("soloist", "cache")]) {
				try {
					foreach (FileInfo file in new DirectoryInfo(Path.Combine(CacheDirectory, folder)).EnumerateFiles("*", CacheFiles)) {
						try {
							file.Delete();
						}
						catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
						}
					}
				}
				catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
					Log.Write($"Cache clear: {exception.Message}");
				}
			}

			Host.Post(() => {
				_measuring = false;
				Refresh();
			});
		});
	}

	private static string FormatSize(long bytes) => bytes switch {
		>= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
		>= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
		>= 1L << 10 => $"{bytes / 1024d:0} KB",
		_ => $"{bytes} B",
	};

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
