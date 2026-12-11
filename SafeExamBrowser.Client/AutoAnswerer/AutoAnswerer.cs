/*
 * Auto-answerer - bundled into the SEB client process.
 *
 * Mirrors the macOS payload (Pocimin/seb-unlock) behaviour:
 *
 *   Shift+Z  scrape the visible page as text, ask Agnes, overlay the ANSWER
 *   Shift+X  same page, overlay the one-line WHY
 *
 * Text, not a screenshot: the macOS build reads document.body.innerText plus image alt text plus the
 * text of same-origin iframes and sends that, capped at 20000 characters. The overlay is hidden while
 * restrictions are on. If the page cannot be scraped the screenshot path is still there as a fallback,
 * so a browser without a debugging port answers the old way instead of failing.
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
		}

		private const string AgnesEndpoint = "https://apihub.agnes-ai.com/v1/chat/completions";
		private const string AgnesKey = "sk-AdPqwv7syLhPyYHXbWsmSlM1SBSLkwOqvKf854RBonEw2pXS";

		/// <summary>
		/// The macOS system prompt, verbatim. Two lines out, no prose: the second line is what Shift+X shows.
		/// </summary>
		private const string AnswerPrompt =
			"You are a careful exam solver. The user sends raw text scraped from a quiz page.\n" +
			"1. Read each question and every option completely before deciding.\n" +
			"2. Eliminate wrong options first. For math, compute exactly and double-check the result.\n" +
			"3. If the page has no question, or it is ambiguous, do not invent one.\n" +
			"Reply with exactly two lines and nothing else:\n" +
			"ANSWER: <only the option letters, e.g. B or AC, or the shortest exact math value; one per question in page order, comma separated>\n" +
			"WHY: <at most 8 words, a fact taken from the question text or the calculation; write 'unsure' if you are not sure>";

		private const string VisionPrompt =
			"You are a careful exam solver. The user sends a screenshot of a quiz page. " +
			"Read the question and every option, then reply with only the option letter, or the shortest exact answer. " +
			"No explanation, no markdown.";

		private static readonly Model[] Answerers = { };

		private static readonly Model Agnes = new Model
		{
			Label = "A", Name = "Agnes", Endpoint = AgnesEndpoint, ApiKey = AgnesKey, Id = "agnes-3.0-flash"
		};

		/// <summary>
		/// Values the macOS payload treats as "there is no answer" instead of showing them to the user.
		/// </summary>
		private static readonly string[] NoAnswerSentinels = { "N/A", "NA", "NO_DATA", "NONE", "UNSURE", "NO ANSWER", "NONE." };

		private static AutoAnswererOverlay overlay;
		private static int busy;

		/// <summary>
		/// Page text and WHY line from the last answer request. Shift+X shows that line instead
		/// of asking the model again while the page has not changed - the explanation is already
		/// part of the answer response, exactly like the macOS payload's two-line contract.
		/// </summary>
		private static string lastPage;
		private static string lastWhy;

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
					Log("error: " + e);
					overlay.Post(() => overlay.ShowResult("ERR: " + e.Message));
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
				var started = DateTime.UtcNow;
				var page = PageScraper.Scrape();
				string answer;

				overlay.Post(() => overlay.ShowResult("..."));

				if (page != null && !string.IsNullOrWhiteSpace(page.Text))
				{
					// Pictures without alt text are invisible to a text-only read. When the page has any, the
					// screenshot goes along with the text so a question that only exists as an image still works.
					var image = page.Images > page.Alts ? Capture() : null;

					if (image != null)
					{
						Log("page has " + (page.Images - page.Alts) + " image(s) without alt text, sending text + screenshot");
					}

					string why;

					answer = AskText(AnswerPrompt, page.Text, image, out why);
					lastPage = page.Text;
					lastWhy = why;
				}
				else
				{
					var image = Capture();

					Log("scrape unavailable, falling back to screenshot (" + image.Length + " chars)");
					answer = Normalize(Request(Agnes, VisionPrompt, image));
					lastPage = null;
					lastWhy = null;
				}

				Log("answer: " + (answer ?? "(null)") + " in " + (DateTime.UtcNow - started).TotalSeconds.ToString("0.00") + "s");

				var shown = string.IsNullOrWhiteSpace(answer) ? "(no answer)" : answer;

				overlay.Post(() => overlay.ShowResult(shown));
			});
		}

		private static void Explain()
		{
			Log("Explain requested");

			if (!TryBegin())
			{
				Log("Explain ignored (busy)");
				return;
			}

			Run(() =>
			{
				var page = PageScraper.Scrape();

				overlay.Post(() => overlay.ShowResult("..."));

				if (page == null || string.IsNullOrWhiteSpace(page.Text))
				{
					var image = Capture();
					var fallback = Normalize(Request(Agnes, VisionPrompt + " Give one short reason.", image));

					overlay.Post(() => overlay.ShowResult(string.IsNullOrWhiteSpace(fallback) ? "(no answer)" : fallback));
					return;
				}

				// The WHY is already in the last answer response: show it while the page is unchanged.
				if (page.Text == lastPage && !string.IsNullOrEmpty(lastWhy))
				{
					Log("why (cached): " + lastWhy);
					overlay.Post(() => overlay.ShowResult(lastWhy));
					return;
				}

				var picture = page.Images > page.Alts ? Capture() : null;
				var raw = RequestText(Agnes, AnswerPrompt, page.Text, picture);
				var why = LineStartingWith(raw, "WHY:");
				var text = string.IsNullOrWhiteSpace(why) ? "(no answer)" : why;

				lastPage = page.Text;
				lastWhy = why;

				Log("why: " + text);
				overlay.Post(() => overlay.ShowResult(text));
			});
		}

		/// <summary>
		/// Sends the scraped page text and returns only the ANSWER line, cleaned to what the user types in.
		/// </summary>
		private static string AskText(string prompt, string page, string imageB64, out string why)
		{
			var raw = RequestText(Agnes, prompt, page, imageB64);
			var answer = LineStartingWith(raw, "ANSWER:");

			why = LineStartingWith(raw, "WHY:");

			if (string.IsNullOrWhiteSpace(answer))
			{
				// The model ignored the two-line contract; take its first meaningful line instead of nothing.
				answer = Normalize(raw);
			}

			return CleanAnswer(answer);
		}

		/// <summary>
		/// Sends the scraped page text and, when the page carries pictures the text cannot describe, the
		/// screenshot with it. One request, both inputs.
		/// </summary>
		private static string RequestText(Model model, string prompt, string page, string imageB64 = null)
		{
			object content;

			if (string.IsNullOrEmpty(imageB64))
			{
				content = prompt + "\n\nPage text:\n" + page;
			}
			else
			{
				content = new object[]
				{
					new Dictionary<string, object> { { "type", "text" }, { "text", prompt + "\n\nPage text:\n" + page } },
					new Dictionary<string, object> { { "type", "image_url" }, { "image_url", new Dictionary<string, object> { { "url", "data:image/jpeg;base64," + imageB64 } } } }
				};
			}

			var payload = new Dictionary<string, object>
			{
				{ "model", model.Id },
				{
					"messages", new object[]
					{
						new Dictionary<string, object> { { "role", "user" }, { "content", content } }
					}
				}
			};

			return Post(model, payload);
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

			return Post(model, payload);
		}

		private static string Post(Model model, Dictionary<string, object> payload)
		{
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

					return content;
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

		/// <summary>
		/// Reads choices[0].message.content, falling back to the reasoning fields some gateways return
		/// when the content itself came back empty.
		/// </summary>
		private static string Extract(string raw)
		{
			var parsed = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(raw);
			var choices = parsed != null && parsed.ContainsKey("choices") ? parsed["choices"] as object[] : null;

			if (choices == null || choices.Length == 0)
			{
				return null;
			}

			var first = choices[0] as Dictionary<string, object>;
			var message = first != null && first.ContainsKey("message") ? first["message"] as Dictionary<string, object> : null;

			if (message == null)
			{
				return null;
			}

			foreach (var key in new[] { "content", "reasoning_content", "reasoning" })
			{
				var value = message.ContainsKey(key) ? message[key] as string : null;

				if (!string.IsNullOrWhiteSpace(value))
				{
					return value;
				}
			}

			return null;
		}

		/// <summary>
		/// The value after the last line that starts with the given prefix, e.g. "ANSWER: B" gives "B".
		/// </summary>
		private static string LineStartingWith(string text, string prefix)
		{
			if (string.IsNullOrEmpty(text))
			{
				return null;
			}

			var lines = text.Replace("\r", "").Split('\n');

			foreach (var line in lines)
			{
				var trimmed = line.Trim();

				if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
				{
					var value = trimmed.Substring(prefix.Length).Trim();

					// The contract may be echoed as a placeholder; treat the angle brackets as no answer.
					return value.StartsWith("<") ? null : value;
				}
			}

			return null;
		}

		/// <summary>
		/// Reduces an answer to what is typed into the quiz: bare option letters, a comma separated list of
		/// them, or the shortest exact value. Sentinels mean "nothing to show".
		/// </summary>
		private static string CleanAnswer(string answer)
		{
			if (string.IsNullOrWhiteSpace(answer))
			{
				return null;
			}

			var text = answer.Replace("*", "").Replace("`", "").Trim().TrimEnd('.');
			var upper = text.ToUpperInvariant();

			foreach (var sentinel in NoAnswerSentinels)
			{
				if (upper == sentinel)
				{
					return null;
				}
			}

			// The model answers "no question present" / "no question in the text" instead of the
			// sentinel when the page has nothing to solve; that is not something to show as an answer.
			if (upper.StartsWith("NO QUESTION") || upper.StartsWith("THERE IS NO QUESTION"))
			{
				return null;
			}

			// "B" / "AC" / "B, D" / "A,C" all mean the same thing to the user.
			if (System.Text.RegularExpressions.Regex.IsMatch(text, @"^[A-F](\s*[,;]\s*[A-F])*$"))
			{
				return System.Text.RegularExpressions.Regex.Replace(text, @"\s*[,;]\s*", ",").ToUpperInvariant();
			}

			return text.Length > 60 ? text.Substring(0, 60).TrimEnd() + "..." : text;
		}

		/// <summary>
		/// First line of a free-form reply, for the screenshot path.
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

			return CleanAnswer(firstLine);
		}

		/// <summary>
		/// Whole primary screen, downscaled to 1600px wide and JPEG-encoded. Only used when the page
		/// cannot be scraped, e.g. a browser built without a debugging port.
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
	}
}
