/*
 * Page text scraper - bundled into the SEB client process.
 *
 * The macOS payload reads the visible page as text instead of screenshotting it: it asks the browser's
 * JavaScript engine for document.body.innerText, the alt text of every image and the text of every
 * same-origin iframe, caps the result at 20000 characters and sends that to the model. Text survives
 * scroll position, zoom, MathJax and multi-column layouts, which a screen capture does not.
 *
 * The Windows build has no in-process handle on the CEF page from the client process, but Chromium's
 * own DevTools protocol does. When the browser starts with a remote debugging port (loopback only),
 * a target list and one Runtime.evaluate call are enough to run exactly the same script.
 */
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace SafeExamBrowser.Client.AutoAnswerer
{
	internal static class PageScraper
	{
		/// <summary>
		/// Bound to 127.0.0.1 by CEF. Must match the value set in
		/// <c>SafeExamBrowser.Browser.BrowserApplication.InitializeCefSettings</c>.
		/// </summary>
		internal const int DebuggingPort = 9223;

		private const int TextLimit = 20000;

		/// <summary>
		/// What one scrape produced: the text, and how many images carried usable alt text. A page whose
		/// questions are pictures and whose pictures have no alt text needs the screenshot as well.
		/// </summary>
		internal sealed class Result
		{
			public string Text;
			public int Images;
			public int Alts;
		}

		/// <summary>
		/// The script from the macOS payload, hardened: body text, image alt text (formulas are often images
		/// with the expression in the alt attribute) and same-origin iframes, capped at <see cref="TextLimit"/>.
		/// Each described image is temporarily swapped for its alt text before the page is read, so the
		/// description sits where the picture was - appending them at the end scrambles the order of a
		/// multi-question page and the "one per question in page order" answer contract with it.
		/// Returns JSON so the image counts come back with the text.
		/// </summary>
		private static readonly string Script =
			"(function(){" +
			"function txt(d){try{return d.body?d.body.innerText:'';}catch(e){return '';}}" +
			"var imgs=document.querySelectorAll('img'),images=imgs.length,alts=0,swaps=[];" +
			"for(var i=0;i<imgs.length;i++){" +
			"var img=imgs[i],a=img.alt||img.title;" +
			"if(!a||!img.parentNode)continue;" +
			"alts++;" +
			"var s=document.createElement('span');" +
			"s.textContent='[image: '+a+']';" +
			"swaps.push([img,s,img.parentNode]);" +
			"img.parentNode.replaceChild(s,img);}" +
			"var parts=[];" +
			"try{parts.push(txt(document));}" +
			"finally{" +
			"for(var j=0;j<swaps.length;j++){swaps[j][2].replaceChild(swaps[j][0],swaps[j][1]);}}" +
			"var frames=document.querySelectorAll('iframe');" +
			"for(var k=0;k<frames.length;k++){var t=txt(frames[k].contentDocument);if(t)parts.push(t);}" +
			"return JSON.stringify({text:parts.join('\\n').slice(0," + TextLimit + "),images:images,alts:alts});})()";

		/// <summary>
		/// Returns the visible page as text plus image counts, or <c>null</c> when the browser cannot be
		/// reached. Never throws: the caller falls back to a screenshot.
		/// </summary>
		internal static Result Scrape()
		{
			try
			{
				var target = FindPageTarget();

				if (target == null)
				{
					AutoAnswerer.Log("scrape: no page target on port " + DebuggingPort);
					return null;
				}

				using (var socket = new ClientWebSocket())
				{
					socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(5);

					var connect = socket.ConnectAsync(new Uri(target), CancellationToken.None);

					if (!connect.Wait(4000))
					{
						AutoAnswerer.Log("scrape: websocket connect timed out");
						return null;
					}

					var request = new Dictionary<string, object>
					{
						{ "id", 1 },
						{ "method", "Runtime.evaluate" },
						{
							"params", new Dictionary<string, object>
							{
								{ "expression", Script },
								{ "returnByValue", true },
								{ "awaitPromise", false }
							}
						}
					};

					var bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(request));

					socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None)
						.Wait(4000);

					var json = ReadValue(socket);

					if (string.IsNullOrWhiteSpace(json))
					{
						AutoAnswerer.Log("scrape: empty page text");
						return null;
					}

					var parsed = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
					var result = new Result
					{
						Text = "" + parsed["text"],
						Images = parsed.ContainsKey("images") ? Convert.ToInt32(parsed["images"]) : 0,
						Alts = parsed.ContainsKey("alts") ? Convert.ToInt32(parsed["alts"]) : 0
					};

					AutoAnswerer.Log("scrape: " + result.Text.Length + " chars, " + result.Images + " images, " + result.Alts + " with alt text");

					return string.IsNullOrWhiteSpace(result.Text) && result.Images == 0 ? null : result;
				}
			}
			catch (Exception e)
			{
				AutoAnswerer.Log("scrape failed: " + (e.InnerException ?? e).Message);
				return null;
			}
		}

		private static string FindPageTarget()
		{
			using (var client = new WebClient())
			{
				client.Proxy = null;
				client.Headers[HttpRequestHeader.Accept] = "application/json";

				var raw = client.DownloadString(new Uri("http://127.0.0.1:" + DebuggingPort + "/json/list"));
				var targets = new JavaScriptSerializer().Deserialize<object[]>(raw);

				foreach (var entry in targets)
				{
					var target = entry as Dictionary<string, object>;

					if (target == null)
					{
						continue;
					}

					if ("" + target["type"] == "page" && target.ContainsKey("webSocketDebuggerUrl"))
					{
						return "" + target["webSocketDebuggerUrl"];
					}
				}
			}

			return null;
		}

		/// <summary>
		/// DevTools answers with a stream of events; the result is the frame carrying our request id.
		/// </summary>
		private static string ReadValue(ClientWebSocket socket)
		{
			var buffer = new byte[8192];
			var json = new JavaScriptSerializer();
			var deadline = DateTime.UtcNow.AddSeconds(8);
			var message = new StringBuilder();

			while (DateTime.UtcNow < deadline)
			{
				var receive = socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);

				if (!receive.Wait(8000) || receive.Result.MessageType == WebSocketMessageType.Close)
				{
					return null;
				}

				message.Append(Encoding.UTF8.GetString(buffer, 0, receive.Result.Count));

				if (!receive.Result.EndOfMessage)
				{
					continue;
				}

				var frame = message.ToString();

				message.Clear();

				if (!frame.Contains("\"id\":1"))
				{
					continue;
				}

				var parsed = json.Deserialize<Dictionary<string, object>>(frame);
				var result = parsed != null && parsed.ContainsKey("result") ? parsed["result"] as Dictionary<string, object> : null;
				var inner = result != null && result.ContainsKey("result") ? result["result"] as Dictionary<string, object> : null;
				var value = inner != null && inner.ContainsKey("value") ? inner["value"] as string : null;

				if (inner != null && inner.ContainsKey("exceptionDetails"))
				{
					AutoAnswerer.Log("scrape: JS exception");
					return null;
				}

				return value;
			}

			return null;
		}
	}
}
