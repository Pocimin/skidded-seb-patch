using patch_seb.Properties;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace patch_seb
{
	public class PayloadFile
	{
		public string Name;
		public byte[] Data;
		public string Sha256;
	}

	public class PayloadSet
	{
		public string Arch;
		public string PayloadVersion;
		public bool FromCloud;
		public List<PayloadFile> Files = new List<PayloadFile>();

		public PayloadFile this[string name]
		{
			get { return Files.Find(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)); }
		}
	}

	public static class PatchEngine
	{
		public static readonly string[] PayloadFileNames = new string[]
		{
			"SafeExamBrowser.exe",
			"SafeExamBrowser.Client.exe",
			"SafeExamBrowser.Configuration.dll",
			"SafeExamBrowser.Monitoring.dll",
			"SafeExamBrowser.Browser.dll",
			"SafeExamBrowser.UserInterface.Desktop.dll",
			"SafeExamBrowser.UserInterface.Mobile.dll"
		};

		private static readonly string[] ProcessNames = new string[] { "SafeExamBrowser", "SafeExamBrowser.Client", "SafeExamBrowser.Browser" };

		public static string Sha256(byte[] data)
		{
			using (var sha = SHA256.Create())
			{
				return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", string.Empty).ToLowerInvariant();
			}
		}

		public static string Sha256File(string path)
		{
			return Sha256(File.ReadAllBytes(path));
		}

		public static bool IsSebRunning()
		{
			foreach (var name in ProcessNames)
			{
				if (Process.GetProcessesByName(name).Length > 0)
				{
					return true;
				}
			}

			return false;
		}

		public static void KillRunningSeb(Action<string> log)
		{
			foreach (var name in ProcessNames)
			{
				try
				{
					foreach (var process in Process.GetProcessesByName(name))
					{
						log("[INFO] Safe Exam Browser is running - stopping process '" + process.ProcessName + "' (PID " + process.Id + ")...");
						try
						{
							process.Kill();
						}
						catch (Exception e)
						{
							log("[WARNING] Could not stop '" + process.ProcessName + "': " + e.Message);
						}

						try
						{
							if (!process.WaitForExit(10000))
							{
								log("[WARNING] Process '" + process.ProcessName + "' did not exit within 10 seconds.");
							}
						}
						catch
						{
						}
					}
				}
				catch (Exception e)
				{
					log("[WARNING] Error while looking for running Safe Exam Browser processes: " + e.Message);
				}
			}
		}

		public static List<string> FindStaleFiles(string installPath, PayloadSet set)
		{
			var stale = new List<string>();

			foreach (var file in set.Files)
			{
				var target = Path.Combine(installPath, file.Name);

				if (!File.Exists(target))
				{
					stale.Add(file.Name);
					continue;
				}

				var hash = Sha256File(target);

				if (!string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
				{
					stale.Add(file.Name);
				}
			}

			return stale;
		}

		public static void WriteFiles(string installPath, PayloadSet set, Action<string> log)
		{
			if (!Directory.Exists(installPath))
			{
				throw new DirectoryNotFoundException("Installation directory does not exist: " + installPath);
			}

			foreach (var file in set.Files)
			{
				var target = Path.Combine(installPath, file.Name);

				for (var attempt = 1; attempt <= 5; attempt++)
				{
					try
					{
						if (File.Exists(target))
						{
							File.Delete(target);
						}

						File.WriteAllBytes(target, file.Data);

						if (!string.Equals(Sha256File(target), file.Sha256, StringComparison.OrdinalIgnoreCase))
						{
							throw new IOException("Written file failed the SHA-256 integrity check.");
						}

						log("[INFO] Wrote " + file.Name + " (" + file.Data.Length + " bytes, SHA-256 verified).");

						break;
					}
					catch (Exception e)
					{
						if (attempt >= 5)
						{
							throw new IOException("Could not write " + file.Name + " after 5 attempts: " + e.Message, e);
						}

						log("[WARNING] Attempt " + attempt + " to write " + file.Name + " failed (" + e.Message + ") - retrying...");
						System.Threading.Thread.Sleep(750);
					}
				}
			}
		}

		public static void BackupSideFiles(string installPath, PayloadSet set, Action<string> log)
		{
			try
			{
				foreach (var file in set.Files)
				{
					var source = Path.Combine(installPath, file.Name);
					var backup = source + ".backup";

					if (!File.Exists(source))
					{
						log("[WARNING] " + file.Name + " is not installed on this target - skipping its side backup.");
						continue;
					}

					if (File.Exists(backup))
					{
						// First backup wins. It is the closest thing to the original install,
						// and overwriting it on a later patch would destroy the only way back.
						log("[INFO] Keeping the existing backup of " + file.Name + ".");
						continue;
					}

					File.Copy(source, backup);
					log("[INFO] Backed up " + file.Name + " to " + file.Name + ".backup.");
				}
			}
			catch (Exception e)
			{
				throw new IOException("Backup failed: " + e.Message, e);
			}
		}

		private static string EscapeJson(string value)
		{
			return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
		}

		public static void BackupToFolder(string installPath, string backupDir, PayloadSet set, Action<string> log)
		{
			try
			{
				Directory.CreateDirectory(backupDir);
				var files = new StringBuilder();
				files.Append("{");
				files.Append("\"installPath\": \"" + EscapeJson(installPath) + "\", ");

				files.Append("\"arch\": \"" + (Environment.Is64BitOperatingSystem ? "x64" : "x86") + "\", ");
				files.Append("\"payloadVersion\": \"" + (set != null && !string.IsNullOrEmpty(set.PayloadVersion) ? set.PayloadVersion : Variables.SupportedSEB) + "\", ");
				files.Append("\"files\": {");

				var first = true;

				foreach (var file in set.Files)
				{
					var name = file.Name;
					var source = Path.Combine(installPath, name);

					if (!File.Exists(source))
					{
						log("[WARNING] " + name + " not found in the installation - skipping backup for it.");
						continue;
					}

					var bytes = File.ReadAllBytes(source);
					var hash = Sha256(bytes);
					File.WriteAllBytes(Path.Combine(backupDir, name), bytes);

					if (!first)
					{
						files.Append(", ");
					}

					first = false;
					files.Append("\"" + name + "\": {\"sha256\": \"" + hash + "\", \"size\": " + bytes.Length + "}");
					log("[INFO] Backed up " + name + " (" + bytes.Length + " bytes) to " + backupDir);
				}

				files.Append("}}");
				File.WriteAllText(Path.Combine(backupDir, "state.json"), files.ToString());
				log("[INFO] Backup state saved for " + installPath);
			}
			catch (Exception e)
			{
				throw new IOException("Backup failed: " + e.Message, e);
			}
		}
	}
}
