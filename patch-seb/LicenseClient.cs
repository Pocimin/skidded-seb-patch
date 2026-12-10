using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using ProtectedData = System.Security.Cryptography.ProtectedData;
using DataProtectionScope = System.Security.Cryptography.DataProtectionScope;

namespace patch_seb
{
	public static class LicenseClient
	{
		private const string StateFileName = ".seb_patch_state";
		private static readonly byte[] StateMagic = Encoding.ASCII.GetBytes("SEB1");

		// A live state older than this gets re-checked against the server on the next run.
		public static readonly TimeSpan ReverifyAfter = TimeSpan.FromHours(12);

		// If the server is unreachable, keep working for this long, then stop.
		public static readonly TimeSpan OfflineGrace = TimeSpan.FromDays(3);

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

			var state = ReadState();

			if (state == null || !state.ContainsKey("expiresAt") || state["expiresAt"] == null)
			{
				return null;
			}

			if (state.ContainsKey("key") && state["key"] != null)
			{
				storedKey = state["key"].ToString();
			}

			return DateTime.TryParse(state["expiresAt"].ToString(), out var parsed) ? (DateTime?)parsed : null;
		}

		public enum VerifyOutcome
		{
			Ok,
			Rejected,
			Offline
		}

		public static bool NeedsReverify()
		{
			string key;
			string hwid;
			var last = GetLastCheck(out key, out hwid);

			if (!last.HasValue)
			{
				return true;
			}

			return DateTime.UtcNow - last.Value.ToUniversalTime() >= ReverifyAfter;
		}

		/// <summary>
		/// Re-checks a stored key against the license server. Offline is not fatal until the
		/// grace window runs out, so a machine that has been off the network for a day still runs.
		/// </summary>
		public static VerifyOutcome Reverify(out string reason, out DateTime? expiry)
		{
			reason = null;
			expiry = null;

			string key;
			string hwid;
			var last = GetLastCheck(out key, out hwid);

			if (string.IsNullOrEmpty(key))
			{
				reason = "no stored key";
				return VerifyOutcome.Rejected;
			}

			var response = Activate(key, Hwid());

			if (response == null)
			{
				if (last.HasValue && DateTime.UtcNow - last.Value.ToUniversalTime() > OfflineGrace)
				{
					reason = "could not reach the license server for " + (int)OfflineGrace.TotalDays + " days";
					return VerifyOutcome.Rejected;
				}

				reason = "license server unreachable";
				return VerifyOutcome.Offline;
			}

			if (!IsOk(response))
			{
				reason = Reason(response);
				return VerifyOutcome.Rejected;
			}

			expiry = Expiry(response);

			if (expiry.HasValue)
			{
				SaveState(key, Hwid(), expiry.Value);
			}

			return VerifyOutcome.Ok;
		}

		public static DateTime? GetLastCheck(out string storedKey, out string storedHwid)
		{
			storedKey = null;
			storedHwid = null;

			var state = ReadState();

			if (state == null)
			{
				return null;
			}

			if (state.ContainsKey("key") && state["key"] != null)
			{
				storedKey = state["key"].ToString();
			}

			if (state.ContainsKey("hwid") && state["hwid"] != null)
			{
				storedHwid = state["hwid"].ToString();
			}

			if (state.ContainsKey("lastCheck") && state["lastCheck"] != null)
			{
				return DateTime.TryParse(state["lastCheck"].ToString(), out var parsed) ? (DateTime?)parsed : null;
			}

			return null;
		}

		public static Dictionary<string, object> Activate(string key, string hwid)
		{
			var body = "{\"key\":\"" + EscapeJson(key) + "\",\"hwid\":\"" + EscapeJson(hwid) + "\"}";

			foreach (var server in Variables.LicenseServerCandidates)
			{
				var verdict = PostActivate(server, body);

				if (verdict != null)
				{
					return verdict;
				}
			}

			// The quick tunnel rotates; endpoint.txt in the repository tracks it.
			var discovered = Variables.DiscoverEndpoint();

			if (discovered != null && Array.IndexOf(Variables.LicenseServerCandidates, discovered) < 0)
			{
				return PostActivate(discovered, body);
			}

			// Every candidate failed at the transport level. Null means "unknown",
			// never "denied" - the caller applies the offline grace window.
			return null;
		}

		private static Dictionary<string, object> PostActivate(string server, string body)
		{
			var client = new WebClient();
			client.Headers[HttpRequestHeader.ContentType] = "application/json";
			client.Headers[HttpRequestHeader.UserAgent] = "patch-seb";

			try
			{
				var raw = client.UploadString(server + "/api/activate", "POST", body);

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

				// A parsed body means the server answered (400/403/etc) - that is a
				// verdict, not a transport failure. Only keep walking on no body.
				if (!string.IsNullOrEmpty(responseBody))
				{
					var verdict = new JavaScriptSerializer().DeserializeObject(responseBody) as Dictionary<string, object>;

					if (verdict != null && verdict.ContainsKey("ok"))
					{
						return verdict;
					}
				}
			}
			catch
			{
			}

			return null;
		}

		public static bool IsOk(Dictionary<string, object> response)
		{
			return response != null && response.ContainsKey("ok") && response["ok"] is bool && (bool)response["ok"];
		}

		public static string Reason(Dictionary<string, object> response)
		{
			if (response != null && response.ContainsKey("reason") && response["reason"] != null)
			{
				var reason = response["reason"].ToString();

				// The server never says "revoked" - a revoked key is just "invalid key".
				// Say it plainly so the person knows to ask for a new key, not to retype.
				return reason == "invalid key" ? "invalid or revoked key" : reason;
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

		/// <summary>
		/// Verification payload is signed with an HMAC over key|hwid|expiresAt|lastCheck.
		/// Without the secret the file cannot be forged, so editing the JSON to extend
		/// the expiry trips the signature and the state is treated as missing.
		/// </summary>
		private static byte[] Sign(string key, string hwid, string expiresAt, string lastCheck)
		{
			using (var mac = new HMACSHA256(Encoding.UTF8.GetBytes(Variables.LicenseStateSecret)))
			{
				return mac.ComputeHash(Encoding.UTF8.GetBytes(key + "|" + hwid + "|" + expiresAt + "|" + lastCheck));
			}
		}

		public static void SaveState(string key, string hwid, DateTime expiresAt, DateTime? lastCheck = null)
		{
			var checkedAt = (lastCheck ?? DateTime.UtcNow).ToString("O");
			var expires = expiresAt.ToUniversalTime().ToString("O");

			var inner = "{\"v\":2,\"key\":\"" + EscapeJson(key) + "\",\"hwid\":\"" + EscapeJson(hwid)
				+ "\",\"expiresAt\":\"" + expires + "\",\"lastCheck\":\"" + checkedAt
				+ "\",\"sig\":\"" + Convert.ToBase64String(Sign(key, hwid, expires, checkedAt)) + "\"}";

			File.WriteAllBytes(StateFilePath(), SealState(inner));
		}

		private static byte[] SealState(string inner)
		{
			var plain = Encoding.UTF8.GetBytes(inner);

			try
			{
				var entropy = Encoding.UTF8.GetBytes("sebpatch-state-v2");
				var cipher = ProtectedData.Protect(plain, entropy, DataProtectionScope.CurrentUser);
				var blob = new byte[StateMagic.Length + cipher.Length];

				Buffer.BlockCopy(StateMagic, 0, blob, 0, StateMagic.Length);
				Buffer.BlockCopy(cipher, 0, blob, StateMagic.Length, cipher.Length);

				return blob;
			}
			catch
			{
				// No DPAPI (rare) - fall back to a plain file. The signature still holds,
				// so tampering is detected either way.
				var text = Encoding.UTF8.GetBytes("SEB0" + inner);

				return text;
			}
		}

		private static Dictionary<string, object> ReadState()
		{
			try
			{
				if (!File.Exists(StateFilePath()))
				{
					return null;
				}

				var blob = File.ReadAllBytes(StateFilePath());
				string json = null;

				if (blob.Length > StateMagic.Length && blob[0] == StateMagic[0] && blob[1] == StateMagic[1]
					&& blob[2] == StateMagic[2] && blob[3] == StateMagic[3])
				{
					var cipher = new byte[blob.Length - StateMagic.Length];

					Buffer.BlockCopy(blob, StateMagic.Length, cipher, 0, cipher.Length);

					var entropy = Encoding.UTF8.GetBytes("sebpatch-state-v2");
					var plain = ProtectedData.Unprotect(cipher, entropy, DataProtectionScope.CurrentUser);

					json = Encoding.UTF8.GetString(plain);
				}
				else
				{
					var text = Encoding.UTF8.GetString(blob);

					if (text.StartsWith("SEB0", StringComparison.Ordinal))
					{
						json = text.Substring(4);
					}
				}

				if (json == null)
				{
					return null;
				}

				var data = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);

				if (data == null || !data.ContainsKey("sig"))
				{
					return null;
				}

				var key = data.ContainsKey("key") && data["key"] != null ? data["key"].ToString() : "";
				var hwid = data.ContainsKey("hwid") && data["hwid"] != null ? data["hwid"].ToString() : "";
				var expires = data.ContainsKey("expiresAt") && data["expiresAt"] != null ? data["expiresAt"].ToString() : "";
				var lastCheck = data.ContainsKey("lastCheck") && data["lastCheck"] != null ? data["lastCheck"].ToString() : "";
				var expected = Convert.ToBase64String(Sign(key, hwid, expires, lastCheck));

				if (!string.Equals(expected, data["sig"].ToString(), StringComparison.Ordinal))
				{
					return null;
				}

				return data;
			}
			catch
			{
				return null;
			}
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
			var keptCount = 0;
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
							// Never delete a payload file without a backup to put back: that is
							// how an expired licence turns into an unbootable SEB.
							keptCount++;
						}
					}
				}

				message = "License expired - restored " + restoredCount + " file(s), left " + keptCount + " in place (no backup).";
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