using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace patch_seb
{
	public static class LicenseClient
	{
		private const string StateFileName = ".seb_patch_state";

		public static string Hwid()
		{
			var seed = "";
			var tried = false;

			try
			{
				using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
				{
					var value = key == null ? null : key.GetValue("MachineGuid", null);

					if (value != null)
					{
						seed = value.ToString();
						tried = true;
					}
				}
			}
			catch
			{
			}

			if (!tried || string.IsNullOrEmpty(seed))
			{
				seed = Environment.MachineName + "\\" + Environment.UserName;
			}

			using (var sha = SHA256.Create())
			{
				return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(seed))).Replace("-", string.Empty).ToLowerInvariant();
			}
		}

		public static string StateFilePath()
		{
			return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, StateFileName);
		}

		public static DateTime? GetStoredExpiry(out string storedKey)
		{
			storedKey = null;

			try
			{
				if (!File.Exists(StateFilePath()))
				{
					return null;
				}

				var serializer = new JavaScriptSerializer();
				var data = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(StateFilePath()));

				if (data != null && data.ContainsKey("expiresAt") && data["expiresAt"] != null)
				{
					if (data.ContainsKey("key") && data["key"] != null)
					{
						storedKey = data["key"].ToString();
					}

					return DateTime.TryParse(data["expiresAt"].ToString(), out var parsed) ? (DateTime?)parsed : null;
				}
			}
			catch
			{
			}

			return null;
		}

		public static Dictionary<string, object> Activate(string key, string hwid)
		{
			var client = new WebClient();
			client.Headers[HttpRequestHeader.ContentType] = "application/json";
			var body = "{\"key\":\"" + EscapeJson(key) + "\",\"hwid\":\"" + EscapeJson(hwid) + "\"}";

			try
			{
				var raw = client.UploadString(Variables.LicenseActivateUrl, "POST", body);

				return new JavaScriptSerializer().DeserializeObject(raw) as Dictionary<string, object>;
			}
			catch (WebException e)
			{
				var responseBody = "";

				if (e.Response != null)
				{
					try
					{
						using (var reader = new StreamReader(e.Response.GetResponseStream()))
						{
							responseBody = reader.ReadToEnd();
						}
					}
					catch
					{
					}
				}

				return new JavaScriptSerializer().DeserializeObject(responseBody) as Dictionary<string, object>;
			}
		}

		public static bool IsOk(Dictionary<string, object> response)
		{
			return response != null && response.ContainsKey("ok") && response["ok"] is bool && (bool)response["ok"];
		}

		public static string Reason(Dictionary<string, object> response)
		{
			if (response != null && response.ContainsKey("reason") && response["reason"] != null)
			{
				return response["reason"].ToString();
			}

			return "unknown license server response";
		}

		public static DateTime? Expiry(Dictionary<string, object> response)
		{
			if (response == null || !response.ContainsKey("expiresAt") || response["expiresAt"] == null)
			{
				return null;
			}

			var raw = response["expiresAt"].ToString().Trim();
			long ms;

			if (long.TryParse(raw, out ms))
			{
				try
				{
					return DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
				}
				catch
				{
					return null;
				}
			}

			return DateTime.TryParse(raw, out var parsed) ? (DateTime?)parsed : null;
		}

		public static void SaveState(string key, string hwid, DateTime expiresAt)
		{
			var data = "{\"key\":\"" + EscapeJson(key) + "\",\"hwid\":\"" + EscapeJson(hwid) + "\",\"expiresAt\":\"" + expiresAt.ToString("O") + "\"}";
			File.WriteAllText(StateFilePath(), data);
		}

		public static void DeleteState()
		{
			try
			{
				if (File.Exists(StateFilePath()))
				{
					File.Delete(StateFilePath());
				}
			}
			catch
			{
			}
		}

		public static string PurgeInstalledPatch(out string message)
		{
			var restoredCount = 0;
			var deletedCount = 0;
			message = "";

			try
			{
				PatchEngine.KillRunningSeb(m => { });

				var envOverride = Environment.GetEnvironmentVariable("SEBPATCH_INSTALL_OVERRIDE");
				var install = string.IsNullOrEmpty(envOverride) ? Form1.SEBPath : envOverride;

				if (Directory.Exists(install))
				{
					foreach (var file in PatchEngine.PayloadFileNames)
					{
						var source = Path.Combine(install, file);
						var backup = source + ".backup";

						if (File.Exists(backup))
						{
							try
							{
								File.Copy(backup, source, true);
								File.Delete(backup);
								restoredCount++;
							}
							catch
							{
							}
						}
						else if (File.Exists(source))
						{
							try
							{
								File.Delete(source);
								deletedCount++;
							}
							catch
							{
							}
						}
					}
				}

				message = "License expired - restored " + restoredCount + " and removed " + deletedCount + " patched file(s).";
			}
			catch (Exception e)
			{
				message = "License expired but I could not clean up fully: " + e.Message;
			}

			DeleteState();

			return message;
		}

		/// <summary>
		/// Checks the stored license state; if expired, purges the patch and returns true (caller should exit).
		/// </summary>
		public static bool CheckStoredAndPurgeIfExpired(out string message)
		{
			message = "";

			string storedKey;
			var expiry = GetStoredExpiry(out storedKey);

			if (expiry.HasValue && DateTime.UtcNow >= expiry.Value.ToUniversalTime())
			{
				message = PurgeInstalledPatch(out message);
				message = "License expired (" + expiry.Value.ToString("g") + "). " + message;

				return true;
			}

			return false;
		}

		public static string PromptForKey()
		{
			using (var form = new Form())
			{
				form.Text = "License Key";
				form.FormBorderStyle = FormBorderStyle.FixedDialog;
				form.MaximizeBox = false;
				form.MinimizeBox = false;
				form.StartPosition = FormStartPosition.CenterScreen;
				form.Width = 460;
				form.Height = 140;

				var label = new Label
				{
					Left = 16,
					Top = 16,
					Width = 400,
					Text = "Enter your license key:"
				};

				var textbox = new TextBox
				{
					Left = 16,
					Top = 44,
					Width = 420
				};

				var ok = new Button
				{
					Text = "OK",
					DialogResult = DialogResult.OK,
					Left = 280,
					Top = 78,
					Width = 80
				};

				var cancel = new Button
				{
					Text = "Cancel",
					DialogResult = DialogResult.Cancel,
					Left = 366,
					Top = 78,
					Width = 80
				};

				form.Controls.Add(label);
				form.Controls.Add(textbox);
				form.Controls.Add(ok);
				form.Controls.Add(cancel);
				form.AcceptButton = ok;
				form.CancelButton = cancel;

				return form.ShowDialog() == DialogResult.OK ? textbox.Text.Trim() : null;
			}
		}

		private static string EscapeJson(string value)
		{
			if (value == null)
			{
				return "";
			}

			return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
		}

		public static string SelfTest(string keyOverride = null)
		{
			var sb = new StringBuilder();
			var hwid = Hwid();
			var testKey = keyOverride;

			if (string.IsNullOrEmpty(testKey))
			{
				testKey = Environment.GetEnvironmentVariable("SEBPATCH_TEST_KEY");
			}

			if (string.IsNullOrEmpty(testKey))
			{
				testKey = "TESTOK";
			}
			sb.Append("{\"hwid\":\"" + hwid + "\"");

			try
			{
				var response = Activate(testKey, hwid);
				sb.Append(",\"activateOk\":\"" + IsOk(response) + "\"");
				sb.Append(",\"activateReason\":\"" + EscapeJson(Reason(response)) + "\"");
				var expiry = Expiry(response);

				if (expiry.HasValue)
				{
					SaveState(testKey, hwid, expiry.Value);
				}
			}
			catch (Exception e)
			{
				sb.Append(",\"activateError\":\"" + EscapeJson(e.Message) + "\"");
			}

			string storedKey;
			var stored = GetStoredExpiry(out storedKey);
			sb.Append(",\"stateExists\":\"" + File.Exists(StateFilePath()) + "\"");
			sb.Append(",\"storedExpiry\":\"" + (stored.HasValue ? stored.Value.ToString("o") : "") + "\"");

			// expire + purge path
			SaveState("TESTOK", hwid, DateTime.UtcNow.AddMinutes(-5));
			var purged = CheckStoredAndPurgeIfExpired(out var purgeMessage);
			sb.Append(",\"purgedExpired\":\"" + purged + "\"");
			sb.Append(",\"purgeMessage\":\"" + EscapeJson(purgeMessage) + "\"");
			sb.Append(",\"stateAfterPurge\":\"" + File.Exists(StateFilePath()) + "\"");

			// restore a live-ish state so normal runs are not blocked after a selftest
			SaveState("TESTOK", hwid, DateTime.UtcNow.AddHours(1));
			sb.Append(",\"hwidMatch\":\"" + string.Equals(hwid, Hwid(), StringComparison.OrdinalIgnoreCase) + "\"");
			sb.Append("}");

			return sb.ToString();
		}
	}
}