using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Core.Native;
using Tempo.Theming;
using Tempo.UI.Controls;

namespace Tempo.Shell.Controls;

public sealed class PresetDialog : Panel
{
	private const float Width = 372f;
	private const float Inset = 24f;
	private const float ErrorHeight = 32f;
	private const float RowHeight = 40f;
	private const int MaxLength = 100;

	private readonly Action<string> _saved;
	private readonly TextEntry _name = new() { Radius = Lucid.SmallRadius, FontSize = 14f, Placeholder = "Enter preset name" };
	private readonly PillButton _save;
	private readonly GlyphButton _close;
	private string? _error;

	private PresetDialog(Action<string> saved) {
		_saved = saved;
		KeyboardInputEnabled = true;
		_save = new PillButton("Save", Submit, primary: true);
		_close = new GlyphButton("dismiss", 16f, ClosePopup);
		_name.TextChanged = Validate;
		_name.Submitted = Submit;
		_name.KeyPreview = (key, _) => {
			if (key != VirtualKey.Escape) return false;

			ClosePopup();
			return true;
		};
		AddChild(_name);
		AddChild(_save);
		AddChild(_close);
	}

	public static void Show(Action<string> saved) {
		PresetDialog dialog = new(saved);
		dialog.MakePopup(modal: true);
		dialog._name.RequestFocus();
	}

	public override bool DimsBackground => true;

	public override bool DismissOnFocusLost => false;

	public override bool OnMousePressed(MouseButton button, float x, float y) => true;

	private void Validate() {
		if (_name.Text.Length > MaxLength) {
			_name.SetText(_name.GetString().AsSpan(0, MaxLength));
			return;
		}

		string name = _name.GetString().Trim();
		_error = name.Length == 0 ? "Preset name is required" : CustomPresets.Exists(name) ? "A preset with this name already exists" : null;
		_save.Enabled = _error is null;
		InvalidateLayout();
		Repaint();
	}

	private void Submit() {
		Validate();

		if (_error is not null) return;

		ClosePopup();
		_saved(_name.GetString().Trim());
	}

	public override void PerformLayout() {
		if (Ui is not { } ui) return;

		float scale = Scale;
		float inset = Inset * scale;
		float wide = Width * scale;
		float row = RowHeight * scale;
		float button = 32f * scale;
		float y = inset + button + (16f * scale) + (_error is null ? 0f : (ErrorHeight + Inset) * scale);
		float tall = y + row + inset + row + inset;

		SetBounds(MathF.Round((ui.GetViewportWidth() - wide) / 2f), MathF.Round((ui.GetViewportHeight() - tall) / 2f), wide, tall);
		_close.SetBounds(wide - inset - button + (8f * scale), inset, button, button);
		_name.SetBounds(inset, y, wide - (inset * 2f), row);
		_save.Place(wide - inset - _save.Measure(), y + row + inset, row);
	}

	public override void PaintBackground(IPainter painter) {
		float scale = Scale;
		float radius = Lucid.Radius * scale;
		painter.FillRoundedRectangle(ScreenX, ScreenY, Wide, Tall, radius, Theme.EditorWidgetBackground);
		painter.StrokeRoundedRectangle(ScreenX + (scale / 2f), ScreenY + (scale / 2f), Wide - scale, Tall - scale, radius, scale, Theme.EditorWidgetBorder);
	}

	public override void Paint(IPainter painter) {
		float scale = Scale;
		float inset = Inset * scale;
		Draw.Text(painter, painter.GetUi(20f, strong: true), "Save preset", ScreenX + inset, ScreenY + inset, 32f * scale, Theme.Foreground);

		if (_error is null) return;

		float top = ScreenY + inset + (48f * scale);
		painter.FillRoundedRectangle(ScreenX + inset, top, Wide - (inset * 2f), ErrorHeight * scale, Lucid.SmallRadius * scale, Theme.ErrorForeground.WithAlpha(0.2f));
		Draw.Text(painter, painter.GetUi(12f), _error, ScreenX + inset + (8f * scale), top, ErrorHeight * scale, Theme.Foreground);
	}
}
