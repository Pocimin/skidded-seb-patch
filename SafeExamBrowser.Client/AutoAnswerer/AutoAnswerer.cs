/*
 * Auto-answerer - bundled into the SEP client process.
 *
 * Shift+Z (handled by the keyboard interceptor) asks for an answer. There is no
 * watcher, no polling, no question-change detection: one keypress, one screenshot,
 * one request. The overlay sits in the bottom-left corner and shows plain text only.
 */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace SafeExamBrowser.Client.AutoAnswerer
{
	internal static class AutoAnswerer
	{
		private const string Endpoint = "https://apihub.agnes-ai.com/v1/chat/completions";
		private const string Model = "agnes-3.0-flash";
		private const string BakedKey = "sk-AdPqwv7syLhPyYHXbWsmSlM1SBSLkwOqvKf854RBonEw2pXS";

		private const string Prompt =
			"Answer the exam question in the screenshot. " +
			"If it is multiple-choice, reply with ONLY the option letter (A, B, C or D). " +
			"If it involves math, numbers, equations, symbols, fractions, integrals or LaTeX, add one short line of working, max 12 words. " +
			"If it is not multiple-choice, reply with ONLY the shortest correct answer. " +
			"No preamble, no restating the question, no markdown, no formatting.";

		private static AutoAnswererOverlay overlay;
		private static int busy;

		public static void Start()
		{
			if (overlay != null)
			{
				return;
			}

			overlay = new AutoAnswererOverlay();
			overlay.Show();
			overlay.Hide();

			// The keyboard interceptor owns Shift+Z and raises this on the hook thread.
			Monitoring.InputLockState.AnswerRequested += Ask;
		}

		public static void Stop()
		{
			Monitoring.InputLockState.AnswerRequested -= Ask;
		}

		private static void Ask()
		{
			// Shift+Z is debounced: a held key must not queue ten requests.
			if (Interlocked.Exchange(ref busy, 1) == 1)
			{
				return;
			}

			var thread = new Thread(() =>
			{
				try
				{
					var image = Capture();

					overlay.Post(() => overlay.ShowResult("..."));

					var answer = Request(image);
					var text = Normalize(answer);

					overlay.Post(() => overlay.ShowResult(text));
				}
				catch (Exception e)
				{
					var message = "ERR: " + e.Message;

					overlay.Post(() => overlay.ShowResult(message));
				}
				finally
				{
					Interlocked.Exchange(ref busy, 0);
				}
			})
			{
				IsBackground = true
			};

			thread.Start();
		}

		/// <summary>
		/// Whole primary screen, downscaled to 1600px wide and JPEG-encoded. Wide enough that
		/// MathJax renders legibly, small enough to upload fast.
		/// </summary>
		private static string Capture()
		{
			var bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;

			using (var bmp = new Bitmap(bounds.Width, bounds.Height))
			{
				using (var g = Graphics.FromImage(bmp))
				{
					g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
				}

				var scale = Math.Min(1.0, 1600.0 / bmp.Width);
				var width = Math.Max(1, (int)(bmp.Width * scale));
				var height = Math.Max(1, (int)(bmp.Height * scale));

				using (var small = new Bitmap(width, height))
				using (var sg = Graphics.FromImage(small))
				using (var ms = new MemoryStream())
				{
					sg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
					sg.DrawImage(bmp, 0, 0, width, height);
					small.Save(ms, ImageFormat.Jpeg);

					return Convert.ToBase64String(ms.ToArray());
				}
			}
		}

		private static string Request(string imageB64)
		{
			var key = LoadKey();

			if (string.IsNullOrEmpty(key))
			{
				return "missing key";
			}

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
									new Dictionary<string, object> { { "type", "text" }, { "text", Prompt } },
									new Dictionary<string, object> { { "type", "image_url" }, { "image_url", new Dictionary<string, object> { { "url", "data:image/jpeg;base64," + imageB64 } } } }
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
			request.Timeout = 60000;
			request.ReadWriteTimeout = 60000;

			var body = Encoding.UTF8.GetBytes(json);

			request.ContentLength = body.Length;

			using (var stream = request.GetRequestStream())
			{
				stream.Write(body, 0, body.Length);
			}

			using (var response = (HttpWebResponse)request.GetResponse())
			using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
			{
				return Extract(reader.ReadToEnd());
			}
		}

		private static string Extract(string raw)
		{
			var parsed = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(raw);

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

		/// <summary>
		/// Collapses the model reply to what the overlay shows: the option letter first,
		/// then at most one short line. Anything else gets trimmed away.
		/// </summary>
		private static string Normalize(string answer)
		{
			if (string.IsNullOrEmpty(answer))
			{
				return "(no answer)";
			}

			var text = answer.Replace("\r", "").Trim();

			// Strip markdown emphasis so the overlay stays plain text.
			text = text.Replace("**", "").Replace("__", "").Replace("`", "");

			var lines = new List<string>();

			foreach (var line in text.Split('\n'))
			{
				var trimmed = line.Trim();

				if (trimmed.Length == 0)
				{
					continue;
				}

				lines.Add(trimmed);

				if (lines.Count == 2)
				{
					break;
				}
			}

			if (lines.Count == 0)
			{
				return "(no answer)";
			}

			// A bare letter is the common case - keep it that way.
			if (lines.Count == 1)
			{
				return lines[0];
			}

			var first = lines[0].TrimEnd('.', ':', '-', ' ');
			var second = lines[1];

			return first.Length <= 6 ? first + "  " + second : first + "\n" + second;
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

			return BakedKey;
		}
	}
}
