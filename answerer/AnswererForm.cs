using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace answerer
{
	internal static class ScreenshotCapture
	{
		public static string Capture()
		{
			var bounds = Screen.PrimaryScreen.Bounds;

			using (var bmp = new Bitmap(bounds.Width, bounds.Height))
			{
				using (var g = Graphics.FromImage(bmp))
				{
					g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
				}

				using (var ms = new MemoryStream())
				{
					bmp.Save(ms, ImageFormat.Png);
					return Convert.ToBase64String(ms.ToArray());
				}
			}
		}
	}

	internal static class AgnesClient
	{
		private const string Endpoint = "https://apihub.agnes-ai.com/v1/chat/completions";
		private const string Model = "agnes-2.5-flash";

		public static string Ask(string imageB64, bool explain)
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
			request.Timeout = 60000;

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