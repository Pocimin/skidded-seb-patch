/*
 * Auto-answerer controller - bundled into the SEB client process (3.10.2 fork builds).
 * Hotkeys: Ctrl+Shift+A answer only, Ctrl+Shift+Z answer + explanation, Ctrl+Shift+X show/hide.
 */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Interop;

namespace SafeExamBrowser.Client.AutoAnswerer
{
	internal static class AutoAnswerer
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
		private const string Endpoint = "https://apihub.agnes-ai.com/v1/chat/completions";
		private const string Model = "agnes-2.5-flash";

		[DllImport("user32.dll", SetLastError = true)]
		private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

		[DllImport("user32.dll", SetLastError = true)]
		private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

		private static AutoAnswererOverlay overlay;
		private static HwndSource source;
		private static bool visible = true;

		public static void Start()
		{
			if (source != null)
			{
				return;
			}

			overlay = new AutoAnswererOverlay();
			overlay.Show();
			var hwnd = new System.Windows.Interop.WindowInteropHelper(overlay).Handle;
			source = HwndSource.FromHwnd(hwnd);
			source.AddHook(Hook);

			RegisterHotKey(hwnd, ID_ANSWER, MOD_CONTROL | MOD_SHIFT, VK_A);
			RegisterHotKey(hwnd, ID_EXPLAIN, MOD_CONTROL | MOD_SHIFT, VK_Z);
			RegisterHotKey(hwnd, ID_TOGGLE, MOD_CONTROL | MOD_SHIFT, VK_X);
		}

		private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
		{
			if (msg == WM_HOTKEY)
			{
				var id = wParam.ToInt32();

				if (id == ID_TOGGLE)
				{
					visible = !visible;
					overlay.SetVisible(visible);
				}
				else if (id == ID_ANSWER || id == ID_EXPLAIN)
				{
					Ask(id == ID_EXPLAIN);
				}

				handled = true;
			}

			return IntPtr.Zero;
		}

		private static void Ask(bool explain)
		{
			var thread = new Thread(() =>
			{
				try
				{
					var image = Capture();
					var answer = Request(image, explain);
					overlay.Dispatcher.BeginInvoke((Action)(() => overlay.ShowResult(answer ?? "(no answer)")));
				}
				catch (Exception e)
				{
					overlay.Dispatcher.BeginInvoke((Action)(() => overlay.ShowResult("ERR: " + e.Message)));
				}
			})
			{
				IsBackground = true
			};

			thread.Start();
		}

		private static string Capture()
		{
			var bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;

			using (var bmp = new Bitmap(bounds.Width, bounds.Height))
			{
				using (var g = Graphics.FromImage(bmp))
				{
					g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
				}

				// Downscale + JPEG so the request uploads fast enough to stay inside the timeout.
				var scale = Math.Min(1.0, 1280.0 / (double)bmp.Width);
				var nw = Math.Max(1, (int)(bmp.Width * scale));
				var nh = Math.Max(1, (int)(bmp.Height * scale));

				using (var small = new Bitmap(nw, nh))
				using (var sg = Graphics.FromImage(small))
				using (var ms = new MemoryStream())
				{
					sg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
					sg.DrawImage(bmp, 0, 0, nw, nh);
					small.Save(ms, ImageFormat.Jpeg);

					return Convert.ToBase64String(ms.ToArray());
				}
			}
		}

		private static string Request(string imageB64, bool explain)
		{
			var key = LoadKey();

			if (string.IsNullOrEmpty(key))
			{
				return "missing key";
			}

			var prompt = explain
				? "You are answering a multiple-choice exam question shown in the image. Reply with the correct option letter (A, B, C, or D) followed by a short explanation. Do not add extra formatting."
				: "You are answering a multiple-choice exam question shown in the image. Reply with ONLY the correct option letter (A, B, C, or D). Nothing else.";

			var payload = new Dictionary<string, object>
			{
				{ "model", Model },
				{
					"messages", new object[]
					{
						new Dictionary<string, object>
						{
							{ "role", "user" },
							{
								"content", new object[]
								{
									new Dictionary<string, object> { { "type", "text" }, { "text", prompt } },
									new Dictionary<string, object> { { "type", "image_url" }, { "image_url", new Dictionary<string, object> { { "url", "data:image/png;base64," + imageB64 } } } }
								}
							}
						}
					}
				}
			};

			var json = new JavaScriptSerializer().Serialize(payload);
			var request = (HttpWebRequest)WebRequest.Create(Endpoint);
			request.Method = "POST";
			request.ContentType = "application/json";
			request.Headers[HttpRequestHeader.Authorization] = "Bearer " + key;
			request.Timeout = 120000;
			request.ReadWriteTimeout = 120000;

			var bodyBytes = Encoding.UTF8.GetBytes(json);
			request.ContentLength = bodyBytes.Length;

			using (var stream = request.GetRequestStream())
			{
				stream.Write(bodyBytes, 0, bodyBytes.Length);
			}

			using (var response = (HttpWebResponse)request.GetResponse())
			using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
			{
				var text = reader.ReadToEnd();
				var parsed = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text);

				if (parsed != null && parsed.ContainsKey("choices"))
				{
					var choices = parsed["choices"] as object[];

					if (choices != null && choices.Length > 0)
					{
						var first = choices[0] as Dictionary<string, object>;

						if (first != null && first.ContainsKey("message"))
						{
							var message = first["message"] as Dictionary<string, object>;

							if (message != null && message.ContainsKey("content") && message["content"] != null)
							{
								return message["content"].ToString().Trim();
							}
						}
					}
				}

				return null;
			}
		}

		private static string LoadKey()
		{
			var env = Environment.GetEnvironmentVariable("AGNES_API_KEY");

			if (!string.IsNullOrEmpty(env))
			{
				return env.Trim();
			}

			var sidecar = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "agnes.key");

			if (File.Exists(sidecar))
			{
				var value = File.ReadAllText(sidecar).Trim();

				if (value.Length > 0)
				{
					return value;
				}
			}

			return null;
		}
	}
}