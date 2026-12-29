using System.Diagnostics;

using Tempo.Common.Render;
using Tempo.Common.UI;
using Tempo.Core;
using Tempo.Core.Native;
using Tempo.Theming;
using Tempo.UI.Controls;
using Tempo.UI.Framework;

namespace Tempo.UI;

public sealed class UiHost(IRenderSystem renders) : IUiHost
{
	private const nuint ThinkTimerId = 1;
	private const uint ThinkIntervalMs = 16;
	private const long MinWakeMs = 10;
	private const long Unarmed = -2;
	private const int RecoverDelayMs = 500;

	private static readonly PixelRect FrameRequest = new(0, 0, 1, 1);

	private AppWindow? _window;

	private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _work = new();

	public void Post(Action work) {
		_work.Enqueue(work);
		_window?.Wake();
	}

	private Action<uint>? _mediaKey;

	public void OnMediaKey(Action<uint> handler) => _mediaKey = handler;

	private static UiHost? s_host;
	private static nint s_hook;
	private static uint s_heldKey;

	[System.Runtime.InteropServices.UnmanagedCallersOnly]
	private static unsafe nint KeyboardHook(int code, nint wParam, nint lParam) {
		uint key = *(uint*)lParam;

		if (code < 0 || key < 0xAD || key > 0xB3 || s_host is not { _mediaKey: not null } host || (key < 0xB0 && !Settings.Current.VolumeKeys)) return Win32.CallNextHookEx(s_hook, code, wParam, lParam);

		if (wParam != Win32.WmKeyDown && wParam != Win32.WmSysKeyDown) s_heldKey = 0;
		else if (key != s_heldKey || key is 0xAE or 0xAF) host.PressMediaKey(key);

		return 1;
	}

	private void PressMediaKey(uint key) {
		s_heldKey = key;
		Post(() => _mediaKey?.Invoke(key));
	}

	private UiSystem? _ui;
	private PanelTree? _tree;

	public KeyModifiers GetModifiers() => Modifiers();

	private static KeyModifiers Modifiers() => (Win32.IsKeyDown(Win32.VkControl) ? KeyModifiers.Control : 0) | (Win32.IsKeyDown(Win32.VkShift) ? KeyModifiers.Shift : 0) | (Win32.IsKeyDown(Win32.VkMenu) ? KeyModifiers.Alt : 0);

	public bool IsDebugEnabled(UiDebug debug) => debug switch {
		UiDebug.PanelTree => _tree?.IsOpen ?? false,
		UiDebug.Layout => _ui?.VisualizeLayout ?? false,
		UiDebug.Paint => _ui?.VisualizePaint ?? false,
		_ => false,
	};

	public void ToggleDebug(UiDebug debug) {
		if (_ui is not { } ui) return;

		switch (debug) {
			case UiDebug.PanelTree:
				(_tree ??= new PanelTree(ui)).Toggle();
				break;
			case UiDebug.Layout:
				ui.VisualizeLayout = !ui.VisualizeLayout;
				break;
			case UiDebug.Paint:
				ui.VisualizePaint = !ui.VisualizePaint;
				break;
		}

		ui.Root.Repaint();
	}

	public void Minimize() => _window?.Minimize();

	public void ToggleMaximize() => _window?.ToggleMaximize();

	public void Close() => _window?.CloseWindow();

	public int Run(Panel root, IWindowChrome? chrome) {
		AppIdentity.Apply();

		Settings settings = Settings.Load(UserData.SettingsPath);
		WindowState state = WindowState.Load(UserData.WindowStatePath);

		using AppWindow window = new("Tempo", 1280, 800, state);
		_window = window;

		window.Events.HotKey = key => _mediaKey?.Invoke(key);
		s_host = this;

		unsafe {
			s_hook = Win32.SetWindowsHookEx(13, &KeyboardHook, Win32.GetModuleHandle(null), 0);
		}

		if (s_hook == 0) Log.Write("Media key hook failed");

		float scale = window.DpiScale * settings.ZoomFactor;

		renders.Init(window.Handle, window.ClientWidth, window.ClientHeight, window.Dpi, settings.UiFontFamily, settings.UiFontSize, scale);

		try {
			return Loop(window, root, chrome, settings, scale);
		}
		finally {
			if (s_hook != 0) Win32.UnhookWindowsHookEx(s_hook);

			s_hook = 0;
			s_host = null;
			renders.Shutdown();
			_window = null;
		}
	}

	private int Loop(AppWindow window, Panel root, IWindowChrome? chrome, Settings settings, float scale) {
		IRenderDevice device = renders.GetDevice();
		IFontSet fonts = renders.GetFonts();
		IPainter painter = renders.GetPainter();

		DamageRegion pending = new();
		DamageRegion frame = new();
		bool frameRequested = false;
		bool rendering = false;
		bool recovering = false;
		string? lastFailure = null;
		long armed = UiSystem.NoWake;
		long lastThink = Stopwatch.GetTimestamp();

		void RequestFrame() {
			if (frameRequested) return;

			frameRequested = true;
			window.Invalidate(FrameRequest);
		}

		Action<PixelRect>? notePaint = null;

		void Damage(PixelRect rect) {
			pending.Add(rect);
			notePaint?.Invoke(rect);
			RequestFrame();
		}

		UiSystem ui = new(Damage, RequestFrame, () => scale, Modifiers) { Fonts = fonts };
		_ui = ui;
		notePaint = ui.NotePaint;
		ui.Root.AddChild(root);
		root.Dock = DockType.Fill;

		void SyncWake() {
			long wake = ui.NextWake;

			if (wake == armed) return;

			armed = wake;

			if (wake == UiSystem.NoWake) {
				window.StopTimer(ThinkTimerId);
				return;
			}

			long now = Stopwatch.GetTimestamp();

			if (wake == UiSystem.ContinuousWake) {
				lastThink = now;
				window.StartTimer(ThinkTimerId, ThinkIntervalMs);
				return;
			}

			window.StartTimer(ThinkTimerId, (uint)Math.Max(MinWakeMs, (wake - now) * 1000 / Stopwatch.Frequency + 1));
		}

		ui.WakeChanged = SyncWake;

		void ScheduleRecovery() {
			if (recovering) return;

			recovering = true;
			_ = Task.Delay(RecoverDelayMs).ContinueWith(_ => Post(Recover), TaskScheduler.Default);
		}

		void Recover() {
			recovering = false;

			if (!renders.Recover()) {
				ScheduleRecovery();
				return;
			}

			Log.Write("Render device restored");
			Damage(PixelRect.FromSize(device.GetWidth(), device.GetHeight()));
		}

		void RenderFrame(PixelRect windowsDamage) {
			frameRequested = false;
			PixelRect surface = PixelRect.FromSize(device.GetWidth(), device.GetHeight());

			if (pending.IsEmpty || (!FrameRequest.Contains(windowsDamage) && !pending.Bounds().Contains(windowsDamage))) pending.Add(windowsDamage);

			frame.Clear();
			frame.Add(pending);
			pending.Clear();

			if (frame.IsEmpty) return;

			ui.Layout(device.GetWidth(), device.GetHeight());

			device.BeginDraw();

			for (int pass = 0; pass < frame.Count; pass++) {
				PixelRect repaint = frame[pass].Intersect(surface);

				if (repaint.IsEmpty || !device.BeginPass(repaint.Left, repaint.Top, repaint.Right, repaint.Bottom)) continue;

				painter.BeginFrame(repaint);
				painter.PushClip(repaint.Left, repaint.Top, repaint.Width, repaint.Height);
				device.Clear(Theme.WindowBackground);

				try {
					ui.Paint(painter, repaint);
				}
				catch (Exception exception) {
					painter.UnwindClips();
					Log.Write($"Render failed: {exception}");
				}

				painter.PopClip();
				device.EndPass();
			}

			device.EndDraw();
			painter.EndFrame();
			SyncWake();

			if (device.GetLastFailure() is { } failure && failure != lastFailure) Log.Write($"Render device: {failure}");

			lastFailure = device.GetLastFailure();

			if (device.IsLost()) ScheduleRecovery();
		}

		void RenderNow() {
			rendering = true;

			try {
				pending.Add(PixelRect.FromSize(device.GetWidth(), device.GetHeight()));
				RenderFrame(PixelRect.FromSize(device.GetWidth(), device.GetHeight()));
			}
			finally {
				rendering = false;
			}
		}

		void Rescale() {
			scale = window.DpiScale * settings.ZoomFactor;
			fonts.Rescale(scale);
			Damage(PixelRect.FromSize(device.GetWidth(), device.GetHeight()));
		}

		window.HitTestTitleBar = (x, y) => {
			if (chrome is null) return Win32.HtClient;

			chrome.SetMaximized(window.IsMaximized);

			return chrome.HitTest(x, y) switch {
				WindowHit.Caption => Win32.HtCaption,
				WindowHit.Minimize => Win32.HtMinButton,
				WindowHit.Maximize => Win32.HtMaxButton,
				WindowHit.Close => Win32.HtClose,
				_ => Win32.HtClient,
			};
		};

		window.Events.Render += windowsDamage => {
			if (rendering) return;

			rendering = true;

			try {
				RenderFrame(windowsDamage);
			}
			finally {
				rendering = false;

				if (!pending.IsEmpty) RequestFrame();
			}
		};

		window.Events.Resized += (width, height) => {
			device.Resize(width, height, window.Dpi);
			chrome?.SetMaximized(window.IsMaximized);

			if (rendering) {
				window.Invalidate();
				return;
			}

			RenderNow();
		};

		window.Events.DpiChanged += _ => Rescale();

		settings.Changed += changed => {
			if (changed.Contains("window.zoomLevel")) Rescale();
		};

		window.Events.Posted += () => {
			for (int remaining = _work.Count; remaining > 0 && _work.TryDequeue(out Action? work); remaining--) {
				try {
					work();
				}
				catch (Exception exception) {
					Log.Write($"Posted work failed: {exception}");
				}
			}
		};

		window.Events.Timer += id => {
			if (id != ThinkTimerId) return;

			long now = Stopwatch.GetTimestamp();
			float delta = (float)Stopwatch.GetElapsedTime(lastThink, now).TotalSeconds;
			lastThink = now;

			ui.RunFrame(delta);

			if (armed != UiSystem.ContinuousWake) armed = Unarmed;

			SyncWake();
		};

		nint arrowCursor = AppWindow.SystemCursor(Win32.IdcArrow);
		nint beamCursor = AppWindow.SystemCursor(Win32.IdcIBeam);
		nint handCursor = AppWindow.SystemCursor(Win32.IdcHand);
		nint resizeWidthCursor = AppWindow.SystemCursor(Win32.IdcSizeWestEast);
		nint resizeHeightCursor = AppWindow.SystemCursor(Win32.IdcSizeNorthSouth);

		window.Cursor = arrowCursor;

		ui.CursorChanged = code => window.Cursor = code switch {
			CursorCode.IBeam => beamCursor,
			CursorCode.Hand => handCursor,
			CursorCode.SizeWestEast => resizeWidthCursor,
			CursorCode.SizeNorthSouth => resizeHeightCursor,
			_ => arrowCursor,
		};

		window.Events.TitleBarMouseMove += (x, y) => ui.InternalCursorMoved(x, y);
		window.Events.TitleBarMouseLeave += ui.InternalCursorExited;
		window.Events.PointerLeftClient += ui.DismissPopups;

		window.Events.MouseMove += (x, y) => {
			if (!ui.InternalCursorMoved(x, y)) window.Cursor = arrowCursor;
		};

		window.Events.MouseWheel += (delta, x, y) => {
			if (ui.InternalMouseWheeled(delta, x, y) || !Win32.IsKeyDown(Win32.VkControl)) return;

			settings.AdjustZoom(delta > 0 ? 0.2f : -0.2f);
		};

		window.Events.MouseHorizontalWheel += (delta, x, y) => ui.InternalMouseHorizontalWheeled(delta, x, y);

		window.Events.MouseDown +=(button, x, y) => ui.InternalMousePressed(button, x, y);
		window.Events.MouseUp += (button, x, y) => ui.InternalMouseReleased(button, x, y);
		window.Events.KeyDown += key => ui.InternalKeyCodePressed(key, Modifiers());
		ui.KeyFallback = (key, modifiers) => {
			if ((modifiers & ~KeyModifiers.Shift) == KeyModifiers.Control) {
				switch (key) {
					case VirtualKey.Plus or VirtualKey.NumpadAdd:
						settings.StepZoom(1);
						return true;

					case VirtualKey.Minus or VirtualKey.NumpadSubtract:
						settings.StepZoom(-1);
						return true;

					case VirtualKey.Zero or VirtualKey.NumpadZero:
						settings.ResetZoom();
						return true;
				}
			}

			if (key != 0x20 || modifiers != 0 || ui.GetFocus() is not null) return false;

			_mediaKey?.Invoke(0xB3);
			return true;
		};

		window.Events.CharacterTyped += character => {
			if (character < ' ' || character == 0x7F || Win32.IsKeyDown(Win32.VkControl)) return;

			ui.InternalKeyTyped(character);
		};

		window.Events.PlacementChanged += () => window.CaptureState().Save(UserData.WindowStatePath);

		window.Show();
		return AppWindow.RunMessageLoop();
	}
}
