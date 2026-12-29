using Tempo.Common.Render;
using Tempo.Common.Spotify;
using Tempo.Common.UI;
using Tempo.Common.Voice;
using Tempo.Core;
using Tempo.Core.Native;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Pages;

public sealed class SettingsPage : ScrollPage
{
	private const float MaxWidth = 900f;
	private const float Padding = 32f;
	private const float SectionGap = 24f;
	private const float RowGap = 8f;
	private const float ColumnGap = 24f;
	private const float LineHeight = 20f;
	private const float ControlHeight = 32f;
	private const float EntryHeight = 40f;
	private const float SearchWidth = 188f;
	private const int MaxCrossfade = 12;

	private const string LoginMethods = "Edit login methods";
	private const string SoloistKey = "Soloist key";
	private const string StreamingQuality = "Streaming quality";
	private const string AutoAdjust = "Auto adjust quality - Recommended setting: On";
	private const string AutoAdjustInfo = "We adjust your audio quality when your internet bandwidth is slow. Turning this off may cause interruptions to your listening.";
	private const string Zoom = "Adjusting the zoom level can help you make the most of Tempo and adapt it to your preferences or needs.";
	private const string ZoomShortcut = "You can also change the zoom level by pressing Ctrl - or Ctrl +.";
	private const string Crossfade = "Crossfade songs";
	private const string Gapless = "Gapless";
	private const string Automix = "Automix - Allow seamless transitions between songs on select playlists";
	private const string Normalize = "Normalize volume - Set the same volume level for all songs";
	private const string VolumeLevel = "Volume level - Adjust the volume for your environment. Loud may diminish audio quality. No effect on audio quality in Normal or Quiet.";
	private const string Mono = "Mono audio - Makes the left and right speakers play the same audio";
	private const string VolumeKeys = "Keyboard volume keys control Tempo instead of Windows";
	private const string EqualizerTitle = "Equalizer";
	private const string VoiceCommands = "Voice commands";
	private const string VoiceMicrophone = "Microphone";
	private const string DefaultMicrophone = "Windows default";
	private const string CacheTitle = "Cache:";
	private const string CacheDescription = "Temporary files that Tempo stores for a faster experience on slow networks";
	private const string Webhook = "Send the track color and volume to a Home Assistant webhook";

	private readonly HashSet<Panel> _placed = [];
	private readonly Dictionary<string, TextWrap> _wraps = [];

	private readonly GlyphButton _search;
	private readonly GlyphButton _clearSearch;
	private readonly TextEntry _filter = new() { Radius = Lucid.SmallRadius, FontSize = 14f, Placeholder = "Search in Settings", TextInset = new Thickness(26f, 0f, 24f, 0f) };
	private bool _searching;
	private string _query = string.Empty;
	private bool _sectionMatches;

	private readonly PillButton _login = new("Edit", static () => Open("https://www.spotify.com/account/login-methods/")) { Outline = true };
	private readonly PillButton _getKey = new("Get a key", static () => Open("https://developer.spotify.com/dashboard/soloist")) { Outline = true };
	private readonly TextEntry _key = new() { Radius = Lucid.SmallRadius, FontSize = 14f, Placeholder = "Paste your Soloist key and press Enter" };
	private string? _keyStatus;

	private readonly SelectBox _quality = new(AudioSettings.QualityNames) { FontSize = 14f };
	private readonly Switch _autoAdjust = new();
	private readonly GlyphButton _autoAdjustInfo = new("info", 14f) { Tip = AutoAdjustInfo, Cursor = CursorCode.Arrow };

	private readonly ZoomPanel _zoom = new();

	private readonly Switch _crossfade = new();
	private readonly Slider _crossfadeSeconds = new() { Live = true, BarHeight = 4f, BarRadius = 2f };
	private readonly Switch _gapless = new();
	private readonly Switch _automix = new();
	private readonly Switch _normalize = new();
	private readonly SelectBox _level = new("Quiet", "Normal", "Loud") { FontSize = 14f };
	private readonly Switch _mono = new();
	private readonly Switch _volumeKeys = new();

	private readonly Switch _equalizer = new();
	private readonly SelectBox _preset = new() { FontSize = 14f, Placeholder = "Manual" };
	private readonly PillButton _savePreset;
	private readonly PillButton _deletePreset;
	private readonly PillButton _resetEqualizer;
	private readonly EqualizerPanel _bands = new();
	private EqualizerPreset[] _presets = [];
	private EqualizerPreset[]? _listedCustom;
	private bool _listedManual;

	private readonly Switch _voice = new();
	private readonly SelectBox _microphone = new(DefaultMicrophone) { FontSize = 14f };
	private Microphone[] _microphones = [];

	private readonly Switch _haEnabled = new();
	private readonly TextEntry _haUrl = new() { Radius = Lucid.SmallRadius, FontSize = 14f, Placeholder = "Track webhook URL" };
	private readonly TextEntry _haWebhook = new() { Radius = Lucid.SmallRadius, FontSize = 14f, Placeholder = "Volume webhook URL" };
	private bool _haLoaded;

	private readonly PillButton _clearCache;
	private long? _cacheSize;
	private bool _measuring;

	private float _left;
	private float _width;

	public SettingsPage() {
		_search = new GlyphButton("search", 16f, OpenSearch) { Tip = "Search in Settings" };
		_clearSearch = new GlyphButton("dismiss", 12f, CloseSearch);
		_filter.TextChanged = () => {
			_query = _filter.GetString().Trim();
			ScrollToTop();
		};
		_filter.FocusLost = () => {
			if (_query.Length > 0) return;

			_searching = false;
			Refresh();
		};
		_filter.KeyPreview = (key, _) => {
			if (key != VirtualKey.Escape) return false;

			CloseSearch();
			return true;
		};
		_filter.PaintAdornment = painter => Draw.Icon(painter, "search", _filter.ScreenX + (16f * Scale), _filter.ScreenY + (_filter.Tall / 2f), 16f * Scale, Theme.DescriptionForeground);

		_key.Submitted = SaveKey;
		_quality.Changed = SetQuality;
		_autoAdjust.Changed = static on => Apply(Current with { AutoAdjust = on });
		_crossfade.Changed = static on => Apply(Current with { Crossfade = on });
		_crossfadeSeconds.Source = static () => Current.CrossfadeSeconds / (float)MaxCrossfade;
		_crossfadeSeconds.Changing = _ => Refresh();
		_crossfadeSeconds.Changed = static value => Apply(Current with { CrossfadeSeconds = Seconds(value) });
		_gapless.Changed = static on => Apply(Current with { Gapless = on });
		_automix.Changed = static on => Apply(Current with { Automix = on });
		_normalize.Changed = static on => Apply(Current with { Normalize = on });
		_level.Changed = static level => Apply(Current with { Loudness = (LoudnessLevel)level });
		_mono.Changed = static on => Apply(Current with { Mono = on });
		_volumeKeys.Changed = on => {
			Settings.Current.SetValue(Settings.VolumeKeysKey, on ? null : false);
			Refresh();
		};

		_equalizer.Changed = static on => Apply(Current with { Equalizer = on });
		_preset.Changed = index => Apply(Current with { Equalizer = true, Gains = _presets[index].Gains });
		_bands.Changed = static (band, gain) => Apply(Current.WithGain(band, gain) with { Equalizer = true });
		_savePreset = new PillButton("Save preset", () => PresetDialog.Show(name => {
			CustomPresets.Save(name, Current);
			Refresh();
		})) { Outline = true };
		_deletePreset = new PillButton("Delete preset", DeletePreset) { Outline = true };
		_resetEqualizer = new PillButton("Reset", static () => Apply(Current with { Equalizer = true, Gains = EqualizerPreset.All[0].Gains })) { Outline = true };

		_voice.Changed = on => {
			VoiceSettings.SetEnabled(on);
			FindMicrophones();
			Refresh();
		};
		_microphone.Changed = index => VoiceSettings.SetMicrophone(index == 0 ? null : _microphones[index - 1].Id);

		_haEnabled.Changed = on => {
			Settings.Current.SetValue("homeAssistant.enabled", on);
			Refresh();
		};
		_haUrl.Submitted = _haUrl.FocusLost = () => Store("homeAssistant.trackWebhook", _haUrl);
		_haWebhook.Submitted = _haWebhook.FocusLost = () => Store("homeAssistant.volumeWebhook", _haWebhook);
		_clearCache = new PillButton("Clear cache", ClearCache) { Outline = true };

		foreach (Panel child in (ReadOnlySpan<Panel>)[_search, _filter, _clearSearch, _login, _getKey, _key, _quality, _autoAdjust, _autoAdjustInfo, _zoom, _crossfade, _crossfadeSeconds, _gapless, _automix, _normalize, _level, _mono, _volumeKeys, _equalizer, _bands, _preset, _savePreset, _deletePreset, _resetEqualizer, _voice, _microphone, _haEnabled, _haUrl, _haWebhook, _clearCache]) AddChild(child);
	}

	protected override float WheelStep => 60f;

	public void Activate() {
		if (!_measuring) _cacheSize = null;

		Player.RefreshAudioSettings();
		FindMicrophones();
		Refresh();
	}

	private static AudioSettings Current => Player.GetAudioSettings();

	private static void Apply(AudioSettings settings) => Player.SetAudioSettings(settings);

	private static void Open(string url) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

	private static int Seconds(float value) => (int)MathF.Round(value * MaxCrossfade);

	private void OpenSearch() {
		_searching = true;
		_filter.Visible = true;
		_filter.RequestFocus();
		Refresh();
	}

	private void CloseSearch() {
		_searching = false;
		_filter.SetText(string.Empty);
		Ui?.SetFocus(null);
		Refresh();
	}

	private void SaveKey() {
		string key = _key.GetString().Trim();

		if (key.Length == 0) return;

		Player.SetKey(key);
		_key.SetText(string.Empty);
		_keyStatus = "Key saved. Starting playback...";
		Refresh();
	}

	private void SetQuality(int quality) {
		if (quality != AudioSettings.Lossless) {
			Apply(Current with { Quality = quality });
			return;
		}

		ConfirmDialog.Show("The highest quality requires more data", "Because lossless streams in the highest quality, you'll want a strong WiFi connection to get smooth playback.", "Turn on lossless", confirmed => {
			if (confirmed) Apply(Current with { Quality = AudioSettings.Lossless });
			else Refresh();
		}, Codicon.Info);
	}

	private void DeletePreset() {
		if (Array.Find(CustomPresets.All, static preset => preset.Matches(Current)) is not { } preset) return;

		CustomPresets.Delete(preset.Name);
		Apply(Current with { Gains = EqualizerPreset.All[0].Gains });
	}

	private static void Store(string key, TextEntry entry) {
		string value = entry.GetString().Trim();
		Settings.Current.SetValue(key, value.Length == 0 ? null : value);
	}

	public override void PerformLayout() {
		_placed.Clear();
		base.PerformLayout();

		foreach (Panel child in Children) child.Visible = _placed.Contains(child);
	}

	private void Place(Panel child, float x, float y, float width, float height) {
		_placed.Add(child);
		child.SetBounds(x, y, width, height);
	}

	protected override float Arrange(float top) {
		float scale = Scale;
		AudioSettings audio = Current;
		float width = MathF.Min(Wide, MaxWidth * scale);
		_left = ((Wide - width) / 2f) + (Padding * scale);
		_width = width - (Padding * 2f * scale);

		float y = Header(top + (Padding * scale));
		y = Account(y);
		y = AudioQuality(audio, y);
		y = ZoomLevel(y);
		y = Playback(audio, y);
		y = VoiceControl(y);
		y = Storage(y);
		y = HomeAssistant(y);

		return y + (Padding * scale);
	}

	private float Header(float y) {
		float scale = Scale;
		float height = 40f * scale;
		float control = ControlHeight * scale;
		float right = _left + _width;
		float controlY = y + ((height - control) / 2f);
		Canvas.Text(Canvas.GetUi(32f, strong: true), "Settings", _left, y, height, Theme.Foreground);

		if (_searching) {
			Place(_filter, right - (SearchWidth * scale), controlY, SearchWidth * scale, control);

			if (_query.Length > 0) Place(_clearSearch, right - (28f * scale), controlY + (4f * scale), 24f * scale, 24f * scale);
		}
		else Place(_search, right - control, controlY, control, control);

		return y + height;
	}

	private float Account(float y) {
		string key = _keyStatus ?? (Player.HasKey() ? "Soloist key - A key is saved on this PC. Paste a new one to replace it." : "Soloist key - Playback needs a key from developer.spotify.com/dashboard/soloist. It is stored encrypted on this PC.");

		if (!Section("Account", ref y, LoginMethods, SoloistKey)) return y;

		if (Shows(LoginMethods)) y = Row(LoginMethods, _login, y);

		if (!Shows(SoloistKey)) return y;

		y = Row(key, _getKey, y);
		return Entry(_key, y);
	}

	private float AudioQuality(AudioSettings audio, float y) {
		if (!Section("Audio quality", ref y, StreamingQuality, AutoAdjust)) return y;

		float scale = Scale;

		if (Shows(StreamingQuality)) {
			float line = LineHeight * scale;
			string device = Player.GetQuality() is { } playing ? $"This computer • Now playing: {playing}" : "This computer";
			Canvas.Text(Canvas.GetUi(14f), StreamingQuality, _left, y, line, Theme.DescriptionForeground);
			Canvas.Icon("devices", _left + (6f * scale), y + line + (line / 2f), 12f * scale, Theme.Foreground);
			Canvas.Text(Canvas.GetUi(12f, strong: true), device, _left + (16f * scale), y + line, line, Theme.Foreground);
			_quality.Selected = audio.Quality;
			Select(_quality, y, line * 2f);
			y += (line * 2f) + (RowGap * scale);
		}

		if (Shows(AutoAdjust)) {
			float size = 24f * scale;
			Place(_autoAdjustInfo, _left + Canvas.GetUi(14f).Measure(AutoAdjust) + (4f * scale), y, size, size);
			y = Toggle(AutoAdjust, _autoAdjust, audio.AutoAdjust, y);
		}

		return y;
	}

	private float ZoomLevel(float y) {
		if (!Section("Zoom level", ref y, Zoom, ZoomShortcut)) return y;

		float scale = Scale;
		y = Label(Zoom, _width, y) + (RowGap * scale);
		Place(_zoom, _left, y + (SectionGap * scale), _width, ZoomPanel.Height * scale);
		y += (ZoomPanel.Height + (SectionGap * 2f)) * scale;
		return Label(ZoomShortcut, _width, y) + (RowGap * scale);
	}

	private float Playback(AudioSettings audio, float y) {
		if (!Section("Playback", ref y, Crossfade, Gapless, Automix, Normalize, VolumeLevel, Mono, VolumeKeys, EqualizerTitle)) return y;

		if (Shows(Crossfade)) {
			if (audio.Crossfade) CrossfadeLength(audio, y);

			y = Toggle(Crossfade, _crossfade, audio.Crossfade, y);
		}

		if (Shows(Gapless)) y = Toggle(Gapless, _gapless, audio.Gapless, y);

		if (Shows(Automix)) y = Toggle(Automix, _automix, audio.Automix, y);

		if (Shows(Normalize)) y = Toggle(Normalize, _normalize, audio.Normalize, y);

		if (Shows(VolumeLevel)) {
			_level.Enabled = audio.Normalize;
			_level.Selected = (int)audio.Loudness;
			float start = y;
			y = Label(VolumeLevel, LabelWidth, y);
			Select(_level, start, y - start);
			y += RowGap * Scale;
		}

		if (Shows(Mono)) y = Toggle(Mono, _mono, audio.Mono, y);

		if (Shows(VolumeKeys)) y = Toggle(VolumeKeys, _volumeKeys, Settings.Current.VolumeKeys, y);

		if (!Shows(EqualizerTitle)) return y;

		y = Toggle(EqualizerTitle, _equalizer, audio.Equalizer, y);
		return Equalizer(audio, y);
	}

	private void FindMicrophones() {
		if (!VoiceSettings.Enabled) return;

		_ = Task.Run(() => {
			Microphone[] found = Voice.GetMicrophones();

			Host.Post(() => {
				_microphones = found;
				_microphone.SetOptions([DefaultMicrophone, .. found.Select(static microphone => microphone.Name)], 1 + Array.FindIndex(found, static microphone => microphone.Id == VoiceSettings.Microphone));
				Refresh();
			});
		});
	}

	private float VoiceControl(float y) {
		if (!Section("Voice", ref y, VoiceCommands, VoiceMicrophone)) return y;

		bool enabled = VoiceSettings.Enabled;

		if (Shows(VoiceCommands)) y = Toggle(VoiceCommands, _voice, enabled, y);

		if (!enabled || !Shows(VoiceMicrophone)) return y;

		float start = y;
		float inset = 6f * Scale;
		y = Label(VoiceMicrophone, LabelWidth, y + inset) + inset;
		Select(_microphone, start, y - start);

		if (Voice.GetError() is { } error) y = Label(error, _width, y);

		return y + (RowGap * Scale);
	}

	private void CrossfadeLength(AudioSettings audio, float y) {
		float scale = Scale;
		ITextFont font = Canvas.GetUi(14f);
		float height = 24f * scale;
		float sliderWidth = LabelWidth * 0.6f;
		float x = _left + font.Measure(Crossfade) + (8f * scale);
		int seconds = _crossfadeSeconds.Dragging ? Seconds(_crossfadeSeconds.DisplayValue) : audio.CrossfadeSeconds;
		Place(_crossfadeSeconds, x, y, sliderWidth, height);
		Canvas.Text(font, $"{seconds} sec", x + sliderWidth + (8f * scale), y, height, Theme.DescriptionForeground);
	}

	private float Equalizer(AudioSettings audio, float y) {
		float scale = Scale;
		float inset = SectionGap * scale;
		float control = ControlHeight * scale;
		float graph = EqualizerPanel.Height * scale;
		float height = (inset * 2f) + (control * 2f) + graph;
		float gap = 8f * scale;
		float x = _left + inset;
		float right = _left + _width - inset;

		Canvas.FillRoundedRectangle(_left, y, _width, height, Lucid.Radius * scale, Theme.InputBackground);
		float top = y + inset;
		ITextFont font = Canvas.GetUi(14f);
		Canvas.Text(font, "Presets", x, top, control, Theme.DescriptionForeground);
		x += font.Measure("Presets") + gap;

		int selected = ListPresets(audio);
		float width = _preset.PreferredWidth(scale) + (12f * scale);
		Place(_preset, x, top, width, control);
		x += width + gap;

		if (_listedManual) Pill(_savePreset, x, top);
		else if (selected >= EqualizerPreset.All.Length) Pill(_deletePreset, x, top);

		top += control;
		_bands.SetGains(audio);
		Place(_bands, _left + inset, top, _width - (inset * 2f), graph);
		Pill(_resetEqualizer, right - _resetEqualizer.Measure(), top + graph);
		return y + height + (RowGap * scale);
	}

	private int ListPresets(AudioSettings audio) {
		EqualizerPreset[] custom = CustomPresets.All;
		bool changed = _listedCustom != custom;

		if (changed) {
			_listedCustom = custom;
			_presets = [.. EqualizerPreset.All, .. custom];
		}

		int selected = -1;

		for (int i = 0; i < _presets.Length && selected < 0; i++)
			if (_presets[i].Matches(audio)) selected = i;

		bool manual = selected < 0;

		if (changed || _listedManual != manual) {
			_listedManual = manual;
			_preset.SetOptions([.. _presets.Select(static preset => preset.Name)], selected);
		}

		_preset.Selected = selected;
		return selected;
	}

	private float Storage(float y) {
		if (!Section("Storage", ref y, CacheTitle, CacheDescription)) return y;

		if (_cacheSize is null && !_measuring) MeasureCache();

		float scale = Scale;
		float line = LineHeight * scale;
		ITextFont font = Canvas.GetUi(14f);
		Canvas.Text(font, CacheTitle, _left, y, line, Theme.Foreground);
		Canvas.Text(font, _cacheSize is { } size ? FormatSize(size) : "Loading", _left + font.Measure(CacheTitle) + (4f * scale), y, line, Theme.DescriptionForeground);
		float bottom = Label(CacheDescription, LabelWidth, y + line);
		_clearCache.Enabled = _cacheSize is > 0;
		Pill(_clearCache, _left + _width - _clearCache.Measure(), y + ((bottom - y - (ControlHeight * scale)) / 2f));
		y = bottom + (RowGap * scale);

		if (_cacheSize is null) return y;

		for (int i = 0; i < _cacheParts.Length; i++) {
			if (_cacheParts[i] == 0) continue;

			Canvas.Text(Canvas.GetUi(12f), i < CacheParts.Length ? CacheParts[i].Name : "Other", _left, y, line, Theme.DescriptionForeground);
			Canvas.Text(Canvas.GetUi(12f), FormatSize(_cacheParts[i]), _left + (96f * scale), y, line, Theme.DescriptionForeground);
			y += line;
		}

		return y;
	}

	private float HomeAssistant(float y) {
		if (!Section("Home Assistant", ref y, Webhook)) return y;

		if (!_haLoaded) {
			_haLoaded = true;
			_haUrl.SetText(Settings.Current.GetString("homeAssistant.trackWebhook") ?? string.Empty);
			_haWebhook.SetText(Settings.Current.GetString("homeAssistant.volumeWebhook") ?? string.Empty);
		}

		y = Toggle(Webhook, _haEnabled, Settings.Current.GetBoolean("homeAssistant.enabled") ?? true, y);
		y = Entry(_haUrl, y);
		return Entry(_haWebhook, y);
	}

	private bool Matches(string text) => _query.Length == 0 || text.Contains(_query, StringComparison.OrdinalIgnoreCase);

	private bool Shows(string text) => _sectionMatches || Matches(text);

	private bool Section(string title, ref float y, params ReadOnlySpan<string> rows) {
		_sectionMatches = Matches(title);
		bool shown = _sectionMatches;

		foreach (string row in rows) shown |= Matches(row);

		if (!shown) return false;

		float scale = Scale;
		float height = 24f * scale;
		y += SectionGap * scale;
		Canvas.Text(Canvas.GetUi(16f, strong: true), title, _left, y, height, Theme.Foreground);
		y += height + (RowGap * scale);
		return true;
	}

	private float LabelWidth => (_width - (ColumnGap * Scale)) * 2f / 3f;

	private float Label(string text, float width, float y) {
		if (!_wraps.TryGetValue(text, out TextWrap? wrap)) _wraps[text] = wrap = new TextWrap();

		float line = LineHeight * Scale;
		ITextFont font = Canvas.GetUi(14f);

		foreach (ReadOnlyMemory<char> part in wrap.Lines(font, text, width, 6)) {
			Canvas.Text(font, part, _left, y, line, Theme.DescriptionForeground);
			y += line;
		}

		return y;
	}

	private float Toggle(string text, Switch toggle, bool on, float y) {
		float scale = Scale;
		float inset = 2f * scale;
		float bottom = Label(text, LabelWidth, y + inset) + inset;
		float width = Switch.Width * scale;
		toggle.Checked = on;
		Place(toggle, _left + _width - width, y, width, bottom - y);
		return bottom + (RowGap * scale);
	}

	private float Row(string text, PillButton button, float y) {
		float scale = Scale;
		float control = ControlHeight * scale;
		float height = Label(text, LabelWidth, y + (6f * scale)) - y;
		height = MathF.Max(control, height + (6f * scale));
		Pill(button, _left + _width - button.Measure(), y + ((height - control) / 2f));
		return y + height + (RowGap * scale);
	}

	private void Select(SelectBox box, float y, float height) {
		float scale = Scale;
		float control = ControlHeight * scale;
		float width = box.PreferredWidth(scale) + (12f * scale);
		Place(box, _left + _width - width, y + ((height - control) / 2f), width, control);
	}

	private void Pill(PillButton button, float x, float y) {
		_placed.Add(button);
		button.Place(x, y, ControlHeight * Scale);
	}

	private float Entry(TextEntry entry, float y) {
		float height = EntryHeight * Scale;
		Place(entry, _left, y, _width, height);
		return y + height + (RowGap * Scale);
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
}
