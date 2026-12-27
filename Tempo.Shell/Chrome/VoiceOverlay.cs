using System.Runtime.InteropServices;

using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Common.Voice;
using Tempo.Theming;

namespace Tempo.Shell.Chrome;

public sealed class VoiceOverlay : Panel
{
	public const float Width = 620f;
	public const float Height = 280f;

	private const float OrbCentre = 0.36f;
	private const float TextTop = 0.62f;
	private const float IconSize = 40f;
	private const float CoverSize = 56f;
	private const float TextPadding = 48f;
	private const float ResultSeconds = 2.2f;
	private const float OpenSpeed = 7f;
	private const float CloseSpeed = 9f;
	private const float AttackSpeed = 22f;
	private const float ReleaseSpeed = 6f;
	private const float SettleSpeed = 8f;
	private const float BurstSeconds = 0.9f;
	private const float WordSeconds = 0.22f;
	private const float HueStep = 0.12f;
	private const int MaxWords = 32;

	[StructLayout(LayoutKind.Sequential)]
	private struct Look
	{
		public float Width;
		public float Height;
		public float Time;
		public float Level;
		public float PrimaryRed;
		public float PrimaryGreen;
		public float PrimaryBlue;
		public float Open;
		public float SecondaryRed;
		public float SecondaryGreen;
		public float SecondaryBlue;
		public float Burst;
		public float TertiaryRed;
		public float TertiaryGreen;
		public float TertiaryBlue;
		public float Calm;
	}

	private IShaderImage? _image;
	private Look _look;
	private bool _listening;
	private VoiceFeedback? _feedback;
	private float _remaining;
	private string _heard = string.Empty;
	private readonly float[] _wordAges = new float[MaxWords];
	private int _words;
	private float _resultAge;

	public VoiceOverlay() {
		Visible = false;
		MouseInputEnabled = false;
	}

	public void Refresh(VoiceState state, string heard) {
		if (state == VoiceState.Listening) {
			if (!_listening) Begin();

			SetHeard(heard);
			return;
		}

		if (!_listening) return;

		_listening = false;

		if (_feedback is null) _remaining = 0f;
	}

	public void Report(VoiceFeedback? feedback) {
		_feedback = feedback;
		_remaining = feedback is null ? 0f : ResultSeconds;
		_resultAge = 0f;
		_look.Burst = feedback is null ? 0f : 0.001f;

		if (feedback is not null) Appear();
	}

	public void Reset() {
		if (_image is not null) Renders.ReleaseImage(_image);

		_image = null;
	}

	private void Begin() {
		_listening = true;
		_feedback = null;
		_heard = string.Empty;
		_words = 0;
		_look.Burst = 0f;
		Appear();
	}

	private void Appear() {
		if (Visible) return;

		_look = new Look { Time = _look.Time % 1000f, Burst = _look.Burst };
		Visible = true;
		SetThinking(true);
	}

	private void SetHeard(string heard) {
		if (heard == _heard) return;

		int words = heard.Length == 0 ? 0 : Math.Min(MaxWords, heard.AsSpan().Count(' ') + 1);

		for (int i = _words; i < words; i++) _wordAges[i] = 0f;

		_heard = heard;
		_words = words;
	}

	public override void OnThink(float deltaSeconds) {
		float delta = MathF.Min(deltaSeconds, 0.05f);
		bool open = _listening || _remaining > 0f;
		float level = _listening ? Voice.GetLevel() : 0f;

		_remaining = _listening ? _remaining : _remaining - delta;
		_resultAge += delta;
		_look.Time += delta * (1f + (_look.Level * 1.6f));
		_look.Level = Approach(_look.Level, level, level > _look.Level ? AttackSpeed : ReleaseSpeed, delta);
		_look.Open = Approach(_look.Open, open ? 1f : 0f, open ? OpenSpeed : CloseSpeed, delta);
		_look.Calm = Approach(_look.Calm, _feedback is null ? 0f : 1f, SettleSpeed, delta);

		if (_look.Burst > 0f) _look.Burst = MathF.Min(1f, _look.Burst + (delta / BurstSeconds));

		for (int i = 0; i < _words; i++) _wordAges[i] += delta;

		if (!open && _look.Open < 0.01f) {
			Hide();
			return;
		}

		RenderLook();
		Repaint();
	}

	private static float Approach(float from, float to, float speed, float delta) => to + ((from - to) * MathF.Exp(-speed * delta));

	private void Hide() {
		SetThinking(false);
		Visible = false;
		_feedback = null;
		Reset();
	}

	private void RenderLook() {
		int width = (int)MathF.Ceiling(Wide);
		int height = (int)MathF.Ceiling(Tall);

		if (width <= 0 || height <= 0) return;

		if (_image is null || _image.GetWidth() != width || _image.GetHeight() != height) {
			Reset();
			_image = Renders.CreateShader("voice", width, height, Marshal.SizeOf<Look>() / sizeof(float));
		}

		Palette.Oklch accent = Palette.ToOklch(Theme.Accent);
		float chroma = MathF.Max(accent.C, 0.1f);
		float hue = accent.H;
		Color primary = Palette.FromOklch(0.74f, chroma * 1.3f, hue);
		Color secondary = Palette.FromOklch(0.62f, chroma * 1.5f, hue + (HueStep * 360f));
		Color tertiary = Palette.FromOklch(0.86f, chroma, hue - (HueStep * 360f));

		_look.Width = width;
		_look.Height = height;
		(_look.PrimaryRed, _look.PrimaryGreen, _look.PrimaryBlue) = (primary.R, primary.G, primary.B);
		(_look.SecondaryRed, _look.SecondaryGreen, _look.SecondaryBlue) = (secondary.R, secondary.G, secondary.B);
		(_look.TertiaryRed, _look.TertiaryGreen, _look.TertiaryBlue) = (tertiary.R, tertiary.G, tertiary.B);
		_image?.Render(MemoryMarshal.Cast<Look, float>(MemoryMarshal.CreateReadOnlySpan(in _look, 1)));
	}

	public override void Paint(IPainter painter) {
		if (_image is not null) painter.DrawImage(_image, ScreenX, ScreenY, Wide, Tall, true);

		if (_feedback is { } feedback) PaintFeedback(painter, feedback);
		else PaintHeard(painter);
	}

	private void PaintFeedback(IPainter painter, VoiceFeedback feedback) {
		float scale = Scale;
		float shown = _look.Open * Ease(_resultAge / 0.3f);
		float centreX = ScreenX + (Wide / 2f);
		float centreY = ScreenY + (Tall * OrbCentre);
		float grow = 0.7f + (0.3f * Ease(_resultAge / 0.35f));

		if (feedback.ImageUrl is { } url && shown > 0.98f) {
			float cover = CoverSize * scale * grow;
			Images.Draw(painter, url, centreX - (cover / 2f), centreY - (cover / 2f), cover, cover, Lucid.Radius * scale, this);
		}
		else if (feedback.ImageUrl is null) Draw.Icon(painter, feedback.Icon, centreX, centreY, IconSize * scale * grow, Theme.Foreground.WithAlpha(shown));

		float top = ScreenY + (Tall * TextTop) + ((1f - shown) * 10f * scale);
		Centre(painter, painter.GetUi(22f, strong: true), feedback.Title, top, 30f * scale, Theme.Foreground.WithAlpha(shown));
		Centre(painter, painter.GetUi(14f), feedback.Subtitle, top + (32f * scale), 20f * scale, Theme.DescriptionForeground.Transparency(shown));
	}

	private void Centre(IPainter painter, ITextFont font, string text, float top, float height, Color color) {
		if (text.Length == 0) return;

		float room = Wide - (TextPadding * 2f * Scale);
		float left = ScreenX + (TextPadding * Scale) + MathF.Max(0f, (room - font.Measure(text)) / 2f);
		painter.PushClip(ScreenX + (TextPadding * Scale), top, room, height);
		Draw.Text(painter, font, text, left, top, height, color);
		painter.PopClip();
	}

	private void PaintHeard(IPainter painter) {
		float scale = Scale;
		float top = ScreenY + (Tall * TextTop);
		float height = 30f * scale;

		if (_words == 0) {
			if (_listening) Centre(painter, painter.GetUi(14f), "Listening", top, height, Theme.DescriptionForeground.Transparency(_look.Open));

			return;
		}

		ITextFont font = painter.GetUi(22f, strong: true);
		float room = Wide - (TextPadding * 2f * scale);
		float width = font.Measure(_heard);
		float x = ScreenX + (TextPadding * scale) + ((room - width) / (width > room ? 1f : 2f));
		float space = font.Measure(" ");
		int word = 0;

		painter.PushClip(ScreenX + (TextPadding * scale), top - (4f * scale), room, height + (16f * scale));

		foreach (Range range in _heard.AsSpan().Split(' ')) {
			ReadOnlySpan<char> text = _heard.AsSpan(range);
			float shown = Ease(_wordAges[Math.Min(word++, MaxWords - 1)] / WordSeconds);
			Draw.Text(painter, font, text, x, top + ((1f - shown) * 10f * scale), height, Theme.Foreground.WithAlpha(shown * _look.Open));
			x += font.Measure(text) + space;
		}

		painter.PopClip();
	}

	private static float Ease(float at) {
		float left = 1f - Math.Clamp(at, 0f, 1f);
		return 1f - (left * left * left);
	}
}
