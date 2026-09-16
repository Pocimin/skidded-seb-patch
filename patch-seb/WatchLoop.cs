using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace patch_seb
{
	public static class WatchLoop
	{
		private static bool IsRestorableName(string name)
		{
			var fileName = Path.GetFileName(name).ToLower();

			if (fileName == "state.json" || fileName == "manifest.json" || fileName.EndsWith(".backup"))
			{
				return false;
			}

			return fileName.EndsWith(".dll", StringComparison.Ordinal) || fileName.EndsWith(".exe", StringComparison.Ordinal);
		}

		public static int Run(string installPath, string backupDir)
		{
			var logFile = Path.Combine(Path.GetTempPath(), "sebpatch_watcher.log");

			Action<string> log = message =>
			{
				try
				{
					File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
				}
				catch
				{
				}
			};

			log("Watcher started. install=" + installPath + " backup=" + backupDir);

			var keepPatch = File.Exists(Path.Combine(Path.GetPathRoot(backupDir) ?? "\\", "sebpatch-no-restore"));
			log(keepPatch
				? "Cleanup on unplug is DISABLED (sebpatch-no-restore found on the drive) - the patch will be left in place."
				: "Cleanup on unplug is enabled - unplugging will restore the previous installation.");

			var backups = new List<PayloadFile>();

			try
			{
				foreach (var path in Directory.GetFiles(backupDir))
				{
					if (!IsRestorableName(path))
					{
						continue;
					}

					var data = File.ReadAllBytes(path);

					backups.Add(new PayloadFile { Name = Path.GetFileName(path), Data = data, Sha256 = PatchEngine.Sha256(data) });
				}

				if (backups.Count == 0)
				{
					log("[ERROR] Backup directory contains no payload files - cannot guarantee a clean restore.");

					return 3;
				}

				long total = 0;

				foreach (var backup in backups)
				{
					total += backup.Data.Length;
				}

				log("Loaded " + backups.Count + " backup files (" + (total / 1024) + " KB) into memory.");
			}
			catch (Exception e)
			{
				log("[ERROR] Failed to load backups: " + e.Message);

				return 3;
			}

			log("Waiting for the removable drive to be unplugged...");

			while (Directory.Exists(backupDir))
			{
				Thread.Sleep(1000);
			}

			log("Backup directory is no longer reachable (drive unplugged). Restoring original files to " + installPath);

			if (keepPatch)
			{
				log("Cleanup is disabled - leaving the patched install in place. Nothing was restored.");

				return 0;
			}

			PatchEngine.KillRunningSeb(log);

			var allRestored = true;

			foreach (var backup in backups)
			{
				var target = Path.Combine(installPath, backup.Name);
				var restored = false;

				for (var attempt = 1; attempt <= 60; attempt++)
				{
					try
					{
						File.WriteAllBytes(target, backup.Data);
						restored = true;

						break;
					}
					catch (Exception e)
					{
						if (attempt % 10 == 0)
						{
							log("[WARNING] Restore attempt " + attempt + " for " + backup.Name + " failed: " + e.Message);
						}

						Thread.Sleep(500);
					}
				}

				if (!restored)
				{
					allRestored = false;
					log("[ERROR] Could not restore " + backup.Name + " after 60 attempts.");
				}
				else
				{
					log("[INFO] Restored " + backup.Name + " (" + backup.Data.Length + " bytes).");
				}
			}

			log(allRestored ? "Restore complete. The previously installed Safe Exam Browser files are back in place." : "Restore finished with errors.");

			return allRestored ? 0 : 2;
		}
	}
}
