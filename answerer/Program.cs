using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace answerer
{
	internal static class Program
	{
		[STAThread]
		static void Main()
		{
			Application.EnableVisualStyles();
			Application.SetCompatibleTextRenderingDefault(false);
			Application.Run(new AnswererForm());
		}
	}

	internal class AnswererForm : Form
	{
		private const int WM_HOTKEY = 0x0312;
		private const uint MOD_CONTROL = 0x0002;
		private const uint MOD_SHIFT = 0x0004;
		private const uint VK_A = 0x41;
		private const uint VK_X = 0x58;
		private const uint VK_Z = 0x5A;
		private const int ID_ANSWER = 1;
		private const int ID_EXPLAIN = 2;
		private const int ID_TOGGLE = 3;

		[DllImport("user32.dll", SetLastError = true)]
		private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

		[DllImport("user32.dll", SetLastError = true)]
		private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

		private Label resultLabel;
		private System.Windows.Forms.Timer hideTimer;
		private bool visibleState = true;

		public AnswererForm()
		{
			FormBorderStyle = FormBorderStyle.None;
			StartPosition = FormStartPosition.Manual;
			TopMost = true;
			ShowInTaskbar = false;
			Opacity = 0.9;
			BackColor = System.Drawing.Color.FromArgb(20, 20, 20);
			Width = 260;
			Height = 60;
			Location = new System.Drawing.Point(Screen.PrimaryScreen.WorkingArea.Right - Width - 12, Screen.PrimaryScreen.WorkingArea.Bottom - Height - 12);

			resultLabel = new Label
			{
				AutoSize = false,
				Dock = DockStyle.Fill,
				TextAlign = System.Drawing.ContentAlignment.MiddleLeft,
				Font = new System.Drawing.Font("Arial", 14, System.Drawing.FontStyle.Bold),
				ForeColor = System.Drawing.Color.Lime,
				BackColor = System.Drawing.Color.Transparent,
				Text = ""
			};
			Controls.Add(resultLabel);

			hideTimer = new System.Windows.Forms.Timer { Interval = 8000 };
			hideTimer.Tick += (s, e) => { hideTimer.Stop(); resultLabel.Text = ""; };

			Shown += (s, e) =>
			{
				var h = Handle;
				RegisterHotKey(h, ID_ANSWER, MOD_CONTROL | MOD_SHIFT, VK_A);
				RegisterHotKey(h, ID_EXPLAIN, MOD_CONTROL | MOD_SHIFT, VK_Z);
				RegisterHotKey(h, ID_TOGGLE, MOD_CONTROL | MOD_SHIFT, VK_X);
			};

			FormClosing += (s, e) =>
			{
				UnregisterHotKey(Handle, ID_ANSWER);
				UnregisterHotKey(Handle, ID_EXPLAIN);
				UnregisterHotKey(Handle, ID_TOGGLE);
			};
		}

		protected override void WndProc(ref Message m)
		{
			if (m.Msg == WM_HOTKEY)
			{
				var id = m.WParam.ToInt32();
				if (id == ID_TOGGLE)
				{
					ToggleVisibility();
				}
				else if (id == ID_ANSWER || id == ID_EXPLAIN)
				{
					ScreenshotThenAsk(id == ID_EXPLAIN);
				}
			}

			base.WndProc(ref m);
		}

		private void ToggleVisibility()
		{
			visibleState = !visibleState;
			Opacity = visibleState ? 0.9 : 0.0;
		}

		private void ScreenshotThenAsk(bool explain)
		{
			resultLabel.Text = "…";
			hideTimer.Stop();

			new Thread(() =>
			{
				try
				{
					var answer = AgnesClient.Ask(ScreenshotCapture.Capture(), explain);
					BeginInvoke((Action)(() =>
					{
						resultLabel.Text = answer ?? "(no answer)";
						hideTimer.Start();
					}));
				}
				catch (Exception e)
				{
					BeginInvoke((Action)(() =>
					{
						resultLabel.Text = "ERR: " + e.Message;
						hideTimer.Start();
					}));
				}
			})
			{ IsBackground = true }
			.Start();
		}
	}
}