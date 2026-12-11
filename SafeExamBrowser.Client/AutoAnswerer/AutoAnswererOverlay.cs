/*
 * Auto-answerer overlay - bottom-left corner, plain text, no chrome.
 *
 * The window is transparent and hit-test-transparent: it never steals focus, never
 * gets clicked, and does not appear in the taskbar. While hidden it is fully collapsed
 * (opacity 0 and no size) so it cannot cover anything.
 */
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace SafeExamBrowser.Client.AutoAnswerer
{
	internal class AutoAnswererOverlay : Window
	{
		private const int GWL_EXSTYLE = -20;
		private const int WS_EX_TRANSPARENT = 0x00000020;
		private const int WS_EX_NOACTIVATE = 0x08000000;
		private const int WS_EX_TOOLWINDOW = 0x00000080;

		private const double OverlayMargin = 12;
		private const double OverlayMaxWidth = 620;

		[DllImport("user32.dll")]
		private static extern int GetWindowLong(IntPtr hWnd, int index);

		[DllImport("user32.dll")]
		private static extern int SetWindowLong(IntPtr hWnd, int index, int value);

		[DllImport("user32.dll")]
		private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

		private const uint MOD_SHIFT = 0x0004;
		private const int WM_HOTKEY = 0x0312;
		private const int HotkeyAnswer = 0x5A01;
		private const int HotkeyExplain = 0x5801;

		private readonly TextBlock text = new TextBlock
		{
			FontFamily = new FontFamily("Segoe UI"),
			FontSize = 13,
			FontWeight = FontWeights.SemiBold,
			Foreground = new SolidColorBrush(Color.FromRgb(0, 0, 0)),
			TextWrapping = TextWrapping.Wrap,
			TextAlignment = TextAlignment.Left
		};

		private string lastValue;

		private bool shown;

		public AutoAnswererOverlay()
		{
			WindowStyle = WindowStyle.None;
			AllowsTransparency = true;
			Background = Brushes.Transparent;
			Topmost = true;
			ShowInTaskbar = false;
			ShowActivated = false;
			Focusable = false;
			IsHitTestVisible = false;
			ResizeMode = ResizeMode.NoResize;
			SizeToContent = SizeToContent.WidthAndHeight;
			MaxWidth = OverlayMaxWidth;
			Content = new Border
			{
				// Black letters need a light plate under them or they vanish on a dark page.
				Background = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
				CornerRadius = new CornerRadius(4),
				Padding = new Thickness(8, 5, 8, 5),
				Child = text
			};
			Opacity = 0.0;

			// Locked = restrictions back on. The answerer goes away with them, and comes back
			// with the last answer once they are off again - it stays on otherwise.
			Monitoring.InputLockState.LockStateChanged += OnLockStateChanged;

			SourceInitialized += (s, e) =>
			{
				ApplyExStyles();
				RegisterHotkeys();
			};

			Loaded += (s, e) => Reposition();
		}

		/// <summary>
		/// A second, independent way in: the low-level keyboard hook can fail to deliver
		/// (it depends on SEB's hook being alive), RegisterHotKey does not. Both firing is
		/// harmless because the answerer debounces.
		/// </summary>
		private void RegisterHotkeys()
		{
			var handle = new WindowInteropHelper(this).Handle;

			HwndSource.FromHwnd(handle)?.AddHook(HotkeyHook);

			var answer = RegisterHotKey(handle, HotkeyAnswer, MOD_SHIFT, 0x5A);
			var explain = RegisterHotKey(handle, HotkeyExplain, MOD_SHIFT, 0x58);

			AutoAnswerer.Log("hotkeys: Shift+Z=" + answer + " Shift+X=" + explain);
		}

		private IntPtr HotkeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
		{
			if (msg != WM_HOTKEY)
			{
				return IntPtr.Zero;
			}

			var id = wParam.ToInt32();

			if (id == HotkeyAnswer)
			{
				AutoAnswerer.Log("hotkey Shift+Z");
				Monitoring.InputLockState.RequestAnswer();
				handled = true;
			}
			else if (id == HotkeyExplain)
			{
				AutoAnswerer.Log("hotkey Shift+X");
				Monitoring.InputLockState.RequestExplain();
				handled = true;
			}

			return IntPtr.Zero;
		}

		public bool IsVisibleNow
		{
			get { return shown; }
		}

		public void Post(Action action)
		{
			Dispatcher.BeginInvoke(action);
		}

		public void ShowResult(string value)
		{
			lastValue = value;
			text.Text = value;
			shown = true;
			Opacity = 1.0;
			Show();
			UpdateLayout();
			Reposition();
		}

		public void SetVisible(bool visible)
		{
			shown = visible;

			if (visible)
			{
				if (string.IsNullOrEmpty(text.Text))
				{
					text.Text = "ready";
				}

				Opacity = 1.0;
				Show();
				UpdateLayout();
				Reposition();
			}
			else
			{
				HideAnswer();
			}
		}

		public void HideAnswer()
		{
			text.Text = "";
			Opacity = 0.0;
			shown = false;
			Hide();
		}

		private void OnLockStateChanged(bool locked)
		{
			Dispatcher.BeginInvoke((Action)(() =>
			{
				if (locked)
				{
					// Restrictions are back: the overlay goes away immediately.
					HideAnswer();
				}
				else if (!string.IsNullOrEmpty(lastValue))
				{
					// Restrictions off again: the last answer is still there, so it comes back.
					ShowResult(lastValue);
				}
			}));
		}

		private void Reposition()
		{
			var area = SystemParameters.WorkArea;

			Left = area.Left + OverlayMargin;
			Top = area.Bottom - ActualHeight - OverlayMargin;

			// Topmost is not enough on its own: SEB's full-screen window is topmost too, and
			// among topmost windows the last one raised wins. Raise ourselves explicitly.
			var handle = new WindowInteropHelper(this).Handle;

			if (handle != IntPtr.Zero)
			{
				SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
			}
		}

		[DllImport("user32.dll")]
		private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

		private void ApplyExStyles()
		{
			var handle = new WindowInteropHelper(this).Handle;
			var style = GetWindowLong(handle, GWL_EXSTYLE);

			SetWindowLong(handle, GWL_EXSTYLE, style | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
		}
	}
}
