using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace patch_seb
{
	internal static class CommandLineRunner
	{
		public static int Run(string[] args)
		{
			if (args[0] == "--watch")
			{
				if (args.Length < 2)
				{
					return 4;
				}

				var parts = args[1].Split('|');

				if (parts.Length != 2)
				{
					return 4;
				}

				return WatchLoop.Run(parts[0].Trim(), parts[1].Trim());
			}

			if (args[0] == "--deploy")
			{
				return args.Length < 2 ? 4 : Deploy(args);
			}

			if (args[0] == "--restore")
			{
				if (args.Length < 2)
				{
					return 4;
				}

				var parts = args[1].Split('|');

				return parts.Length == 2 ? Restore(parts[0].Trim(), parts[1].Trim()) : 4;
			}

			return -1;
		}

		private static int Deploy(string[] args)
		{
			var logFile = LogFileFor("patch-seb_deploy.log");

			Action<string> log = message => Append(logFile, message);

			try
			{
				log("Deploy started, arguments: " + string.Join(" ", args));

				var installPath = args[1].Trim();
				var cloudOff = args.Contains("--cloud-off");
				var backupDir = ExtractOption(args, "--backup");
				var is64bit = Environment.Is64BitOperatingSystem;
				var targetVersion = ExtractOption(args, "--version") ?? DetectInstallVersion(installPath) ?? Variables.SupportedSEB;
				var set = PayloadProvider.GetPayloads(is64bit, targetVersion, log, allowCloud: !cloudOff);

				if (set == null)
				{
					log("[ABORT] No payload source for SEB " + targetVersion + " - nothing was changed.");
					return 5;
				}
				var stale = PatchEngine.FindStaleFiles(installPath, set);

				log("Files to update: " + (stale.Count == 0 ? "none (install already matches)" : string.Join(", ", stale)));

				if (backupDir != null)
				{
					PatchEngine.BackupToFolder(installPath, backupDir, set, log);
				}

				if (PatchEngine.IsSebRunning())
				{
					PatchEngine.KillRunningSeb(log);
				}

				PatchEngine.WriteFiles(installPath, set, log);
				WriteAnswererKey(installPath, log);
				log("Deploy complete (payload build " + set.PayloadVersion + ", source: " + (set.FromCloud ? "GitHub" : "embedded") + ").");

				return 0;
			}
			catch (Exception e)
			{
				log("[ERROR] " + e.Message);
				return 2;
			}
		}

		private static void WriteAnswererKey(string installPath, Action<string> log)
		{
			try
			{
				var key = Environment.GetEnvironmentVariable("AGNES_API_KEY");
				var keySrc = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "agnes.key");

				if (string.IsNullOrEmpty(key) && File.Exists(keySrc))
				{
					key = File.ReadAllText(keySrc).Trim();
				}

				if (!string.IsNullOrEmpty(key))
				{
					File.WriteAllText(Path.Combine(installPath, "agnes.key"), key);
					log("[INFO] Wrote the auto-answerer API key (agnes.key).");
				}
			}
			catch
			{
			}
		}

		private static int Restore(string installPath, string backupDir)
		{
			var logFile = LogFileFor("patch-seb_restore.log");

			Action<string> log = message => Append(logFile, message);

			try
			{
				log("Restore started. install=" + installPath + " backup=" + backupDir);

				var backups = new List<PayloadFile>();

				foreach (var name in PatchEngine.PayloadFileNames)
				{
					var source = Path.Combine(backupDir, name);

					if (!File.Exists(source))
					{
						log("[ERROR] Backup is missing " + name);
						return 3;
					}

					var data = File.ReadAllBytes(source);

					backups.Add(new PayloadFile { Name = name, Data = data, Sha256 = PatchEngine.Sha256(data) });
				}

				var set = new PayloadSet
				{
					Arch = Environment.Is64BitOperatingSystem ? "x64" : "x86",
					PayloadVersion = "restore",
					FromCloud = false,
					Files = backups
				};

				if (PatchEngine.IsSebRunning())
				{
					PatchEngine.KillRunningSeb(log);
				}

				PatchEngine.WriteFiles(installPath, set, log);
				log("Restore complete.");
				return 0;
			}
			catch (Exception e)
			{
				log("[ERROR] " + e.Message);
				return 2;
			}
		}

		private static string ExtractOption(string[] args, string option)
		{
			for (var i = 1; i < args.Length - 1; i++)
			{
				if (args[i] == option)
				{
					return args[i + 1];
				}
			}

			return null;
		}

		private static string DetectInstallVersion(string installPath)
		{
			try
			{
				var exe = Path.Combine(installPath, "SafeExamBrowser.exe");

				if (!File.Exists(exe))
				{
					return null;
				}

				var info = FileVersionInfo.GetVersionInfo(exe);

				if (Variables.IsVersionSupported(info.FileVersion))
				{
					return info.FileVersion;
				}

				if (Variables.IsVersionSupported(info.ProductVersion))
				{
					return info.ProductVersion;
				}
			}
			catch
			{
			}

			return null;
		}

		private static string LogFileFor(string name)
		{
			return Path.Combine(Path.GetTempPath(), name);
		}

		private static void Append(string logFile, string message)
		{
			try
			{
				File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
			}
			catch
			{
			}
		}
	}
}
