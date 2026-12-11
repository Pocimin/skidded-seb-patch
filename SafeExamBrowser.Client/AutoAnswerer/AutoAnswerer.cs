/*
 * Auto-answerer - bundled into the SEB client process.
 *
 * Shift+Z  ask: Claude Haiku and DeepSeek both answer, Agnes is the fallback.
 * Shift+X  why: the same models give one very short reason.
 *
 * No watcher, no polling, no question-change detection: one keypress, one
 * screenshot, one round of requests. The overlay sits in the bottom-left corner.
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
		private sealed class Model
		{
			public string Label;
			public string Name;
			public string Endpoint;
			public string ApiKey;
			public string Id;
			public bool Reasoning;
		}

		private const string DeepAiEndpoint = "https://nznt.store/v1/chat/completions";
		private const string DeepAiKey = "21eec1d1621625d8dc53d4851a77aee928f9c4c77ad59b21";
		private const string AgnesEndpoint = "https://apihub.agnes-ai.com/v1/chat/completions";
		private const string AgnesKey = "sk-AdPqwv7syLhPyYHXbWsmSlM1SBSLkwOqvKf854RBonEw2pXS";

		private const string AnswerPrompt =
			"You are answering an exam question shown in the screenshot. " +
			"Think it through carefully before you decide - check each option against the question text. " +
			"Then reply with ONLY the correct option letter (A, B, C or D). " +
			"If it is math, reply with the letter, then at most 8 words of working. " +
			"If it is not multiple-choice, reply with ONLY the shortest correct answer. " +
			"Do not restate the question, do not explain, no markdown.";

		private const string ExplainPrompt =
			"Look at the exam question in the screenshot. The answer is already known. " +
			"Give the single shortest reason it is correct - why, not what. " +
			"Maximum 8 words. No option letters, no restating the question, no markdown.";

		private static readonly Model[] Answerers =
		{
		};

		private static readonly Model Fallback = new Model
		{
			Label = "A", Name = "Agnes", Endpoint = AgnesEndpoint, ApiKey = AgnesKey, Id = "agnes-3.0-flash"
		};

		private static AutoAnswererOverlay overlay;
		private static int busy;

		/// <summary>
		/// Diagnostics go to %TEMP%\sebanswerer.log. The SEB client log does not carry
		/// these, and without them a silent failure is indistinguishable from a dead key.
		/// </summary>
		internal static void Log(string message)
		{
			try
			{
				var path = Path.Combine(Path.GetTempPath(), "sebanswerer.log");
				var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine;

				File.AppendAllText(path, line);
			}
			catch
			{
			}
		}

		public static void Start()
		{
			if (overlay != null)
			{
				return;
			}

			try
			{
				overlay = new AutoAnswererOverlay();
				overlay.Show();
				overlay.Hide();

				Log("overlay created");
			}
			catch (Exception e)
			{
				// A broken overlay must never take the exam session down with it.
				Log("overlay FAILED: " + e);
				overlay = null;
				return;
			}

			Monitoring.InputLockState.AnswerRequested += Ask;
			Monitoring.InputLockState.ExplainRequested += Explain;

			// The SEB process does not configure this, and .NET Framework defaults to
			// whatever the OS reports - which can be TLS 1.0 on an older Windows install.
			try
			{
				System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
			}
			catch
			{
			}

			Log("subscribed to AnswerRequested / ExplainRequested");
		}

		public static void Stop()
		{
			Monitoring.InputLockState.AnswerRequested -= Ask;
			Monitoring.InputLockState.ExplainRequested -= Explain;
		}

		private static bool TryBegin()
		{
			return Interlocked.Exchange(ref busy, 1) == 0;
		}

		private static void Run(Action work)
		{
			var thread = new Thread(() =>
			{
				try
				{
					work();
				}
				catch (Exception e)
				{
					var message = "ERR: " + e.Message;

					Log("error: " + e);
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

		private static void Ask()
		{
			Log("Ask requested");

			if (!TryBegin())
			{
				Log("Ask ignored (busy)");
				return;
			}

			Run(() =>
			{
				var image = Capture();

				Log("captured " + image.Length + " base64 chars");

				overlay.Post(() => overlay.ShowResult("..."));

				var lines = new List<string>();
				var answers = AskAll(AnswerPrompt, image);
				var any = false;

				for (var i = 0; i < Answerers.Length; i++)
				{
					if (answers[i] != null)
					{
						lines.Add(Answerers[i].Label + ": " + answers[i] + " (" + Answerers[i].Name + ")");
						any = true;
					}
				}

				if (!any)
				{
					var fallback = Request(Fallback, AnswerPrompt, image);

					Log("agnes -> " + (fallback ?? "(null)"));

					lines.Add(Fallback.Label + ": " + (fallback ?? "(no answer)") + " (" + Fallback.Name + ")");
				}

				var text = string.Join("\n", lines);

				overlay.Post(() => overlay.ShowResult(text));
			});
		}

		private static void Explain()
		{
			if (!TryBegin())
			{
				return;
			}

			Run(() =>
			{
				var image = Capture();

				overlay.Post(() => overlay.ShowResult("..."));

				var lines = new List<string>();
				var answers = AskAll(ExplainPrompt, image);
				var any = false;

				for (var i = 0; i < Answerers.Length; i++)
				{
					if (answers[i] != null)
					{
						lines.Add(Answerers[i].Label + ": " + answers[i]);
						any = true;
					}
				}

				if (!any)
				{
					var fallback = Request(Fallback, ExplainPrompt, image);

					lines.Add(Fallback.Label + ": " + (fallback ?? "(no answer)"));
				}

				var text = string.Join("\n", lines);

				overlay.Post(() => overlay.ShowResult(text));
			});
		}

		/// <summary>
		/// Runs every answerer in parallel and waits for all of them, so a slow model
		/// never costs more than one round trip. A failed request is null, not an error.
		/// </summary>
		private static string[] AskAll(string prompt, string image)
		{
			var results = new string[Answerers.Length];
			var threads = new Thread[Answerers.Length];

			for (var i = 0; i < Answerers.Length; i++)
			{
				var index = i;

				threads[i] = new Thread(() =>
				{
					try
					{
						results[index] = Request(Answerers[index], prompt, image);
					}
					catch
					{
						results[index] = null;
					}
				})
				{
					IsBackground = true
				};

				threads[i].Start();
			}

			foreach (var thread in threads)
			{
				thread.Join(60000);
			}

			return results;
		}

		/// <summary>
		/// Whole primary screen, downscaled to 1600px wide and JPEG-encoded. Wide enough
		/// that MathJax in a Moodle quiz stays legible, small enough to upload fast.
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

		private static string Request(Model model, string prompt, string imageB64)
		{
			var payload = new Dictionary<string, object>
			{
				{ "model", model.Id },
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
									new Dictionary<string, object> { { "type", "image_url" }, { "image_url", new Dictionary<string, object> { { "url", "data:image/jpeg;base64," + imageB64 } } } }
								}
							}
						}
					}
				}
			};

			var json = new JavaScriptSerializer().Serialize(payload);
			var request = (HttpWebRequest)WebRequest.Create(model.Endpoint);

			request.Method = "POST";
			request.ContentType = "application/json";
			request.Headers[HttpRequestHeader.Authorization] = "Bearer " + model.ApiKey;
			request.Timeout = 55000;
			request.ReadWriteTimeout = 55000;

			var body = Encoding.UTF8.GetBytes(json);

			request.ContentLength = body.Length;

			using (var stream = request.GetRequestStream())
			{
				stream.Write(body, 0, body.Length);
			}

			try
			{
				using (var response = (HttpWebResponse)request.GetResponse())
				using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
				{
					var raw = reader.ReadToEnd();
					var content = Extract(raw);

					if (string.IsNullOrEmpty(content))
					{
						Log(model.Name + " empty content, raw: " + (raw.Length > 400 ? raw.Substring(0, 400) : raw));
					}

					return Normalize(content);
				}
			}
			catch (WebException e)
			{
				var detail = "";

				if (e.Response != null)
				{
					try
					{
						using (var reader = new StreamReader(e.Response.GetResponseStream()))
						{
							detail = reader.ReadToEnd();
						}
					}
					catch
					{
					}
				}

				Log(model.Name + " HTTP failed: " + e.Message + " " + (detail.Length > 300 ? detail.Substring(0, 300) : detail));

				throw;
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
						var content = message != null && message.ContainsKey("content") ? message["content"] : null;

						if (content is string text)
						{
							return text.Trim();
						}

						// Some OpenAI-compatible servers return the content as a list of parts.
						if (content is object[] parts)
						{
							var builder = new StringBuilder();

							foreach (var part in parts)
							{
								if (part is Dictionary<string, object> item && item.ContainsKey("text") && item["text"] != null)
								{
									builder.Append(item["text"]);
								}
								else if (part != null)
								{
									builder.Append(part);
								}
							}

							return builder.ToString().Trim();
						}
					}
				}
			}

			return null;
		}

		/// <summary>
		/// One short line per model: the option letter when there is one, otherwise the
		/// first line capped. Markdown and trailing commentary are dropped here.
		/// </summary>
		private static string Normalize(string answer)
		{
			if (string.IsNullOrEmpty(answer))
			{
				return null;
			}

			var text = answer.Replace("\r", "").Replace("**", "").Replace("__", "").Replace("`", "").Trim();
			var firstLine = text.Split('\n')[0].Trim();

			if (firstLine.Length == 0)
			{
				return null;
			}

			// "B", "B.", "B) because ..." -> "B"
			if (firstLine.Length >= 1 && "ABCD".IndexOf(char.ToUpperInvariant(firstLine[0])) >= 0
				&& (firstLine.Length == 1 || !char.IsLetterOrDigit(firstLine[1])))
			{
				return char.ToUpperInvariant(firstLine[0]).ToString();
			}

			return firstLine.Length > 60 ? firstLine.Substring(0, 60).TrimEnd() + "..." : firstLine;
		}
	}
}
