using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Windows.Forms;

namespace patch_seb
{
    internal static class Program
    {
        /// <summary>
        /// Punto di ingresso principale dell'applicazione.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
			try
			{
				ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
			}
			catch
			{
			}
#if LICENSED
			if (args.Length >= 2 && string.Equals(args[0], "--lic-self-test", StringComparison.OrdinalIgnoreCase))
			{
				var reportPath = args[1];
				var overrideKey = args.Length >= 3 ? args[2] : Environment.GetEnvironmentVariable("SEBPATCH_TEST_KEY");
				var report = LicenseClient.SelfTest(overrideKey);
				System.IO.File.WriteAllText(reportPath, report);
				Environment.Exit(0);
			}

			// Headless guard mode: ran by the scheduled task, must never prompt.
			if (args.Length >= 1 && string.Equals(args[0], "--enforce-license", StringComparison.OrdinalIgnoreCase))
			{
				Environment.Exit(CommandLineRunner.Run(args));
			}
#endif
#if LICENSED
			var licenseKeyArg = args.Length > 1 ? FindLicenseKeyArg(args) : null;
			var exitCode = EnsureLicensed(licenseKeyArg);

			if (exitCode >= 0)
			{
				Environment.Exit(exitCode);
			}

			EnsureLicenseGuard();
#endif
			if (args.Length > 0)
			{
				var exit = CommandLineRunner.Run(args);

				if (exit >= 0)
				{
					Environment.Exit(exit);
				}
			}
			// Warn the user if running a debug/beta build
#if DEBUG
			var dialog = MessageBox.Show("You're about to run a Debug/Beta build. These builds are NOT production ready, and you should be using them only for testing.\n\nARE YOU SURE TO CONTINUE, KNOWING THE AUTHOR WILL PROVIDE NO SUPPORT FOR YOU?","Safe Exam Browser Patcher",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2);
			if (dialog == DialogResult.No)
			{
				return;
			}
#endif
			// Check if we're running in Windows PE
			if (File.Exists(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\System32\wpeinit.exe"))
			{
				// Running in Windows PE environment, launch the offline patcher
				Application.Run(new OfflinePatcher());
			}
			else
			{
				if (args.Length == 1)
				{
					// Check if the user wants the offline patcher
					if (args[0] == "/offline" || args[0] == "/Offline")
					{
						Application.Run(new OfflinePatcher());
					}
					else
					{
						Application.Run(new Form1());
					}
				}
				else
				{
					Application.Run(new Form1());
				}
			}
        }

#if LICENSED
		/// <summary>
		/// Installs (or refreshes) the scheduled task that reverts the patch when the licence runs
		/// out. Runs as SYSTEM every 30 minutes, so it works even when the patcher is not open.
		/// </summary>
		static void EnsureLicenseGuard()
		{
			try
			{
				var exe = Application.ExecutablePath;
				var task = "SEB Patch License Guard";
				var command = "\"" + exe + "\" --enforce-license";
				var args = "/create /tn \"" + task + "\" /tr \"" + command.Replace("\"", "\\\"") + "\" /sc minute /mo 30 /ru SYSTEM /f";

				var start = new System.Diagnostics.ProcessStartInfo("schtasks.exe", args)
				{
					CreateNoWindow = true,
					UseShellExecute = false,
					WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
				};

				var process = System.Diagnostics.Process.Start(start);

				if (process != null)
				{
					process.WaitForExit(10000);
				}
			}
			catch
			{
			}
		}

		static string FindLicenseKeyArg(string[] args)
		{
			for (var i = 0; i < args.Length - 1; i++)
			{
				if (string.Equals(args[i], "--key", StringComparison.OrdinalIgnoreCase))
				{
					return args[i + 1];
				}
			}

			return null;
		}

		/// <summary>
		/// Licensing gate. Returns -1 to continue, or an exit code (>= 0) when the process must stop.
		/// </summary>
		static int EnsureLicensed(string providedKey)
		{
			try
			{
				string storedKey;
				var expiry = LicenseClient.GetStoredExpiry(out storedKey);

				if (expiry.HasValue && DateTime.UtcNow >= expiry.Value.ToUniversalTime())
				{
					var purgeMessage = LicenseClient.PurgeInstalledPatch(out var message);
					MessageBox.Show("License expired (" + expiry.Value.ToLocalTime().ToString("g") + "). " + purgeMessage,
						"Safe Exam Browser Patch", MessageBoxButtons.OK, MessageBoxIcon.Warning);

					return 7;
				}

				if (expiry.HasValue)
				{
					// Live state, but it is re-checked against the license server so a revoked
					// key stops working and a renewal is picked up without a reinstall.
					if (!LicenseClient.NeedsReverify())
					{
						return -1;
					}

					string reverifyReason;
					DateTime? renewedExpiry;
					var outcome = LicenseClient.Reverify(out reverifyReason, out renewedExpiry);

					if (outcome == LicenseClient.VerifyOutcome.Ok)
					{
						return -1;
					}

					if (outcome == LicenseClient.VerifyOutcome.Offline)
					{
						return -1;
					}

					var purgeReason = LicenseClient.PurgeInstalledPatch(out var purgeText);
					MessageBox.Show("License rejected: " + reverifyReason + "\n\n" + purgeReason,
						"Safe Exam Browser Patch", MessageBoxButtons.OK, MessageBoxIcon.Error);

					return 6;
				}

				var hwid = LicenseClient.Hwid();
				var key = providedKey;

				if (string.IsNullOrEmpty(key))
				{
					key = LicenseClient.PromptForKey();

					if (string.IsNullOrEmpty(key))
					{
						return 5;
					}
				}

				Dictionary<string, object> response;

				try
				{
					response = LicenseClient.Activate(key, hwid);
				}
				catch (Exception e)
				{
					MessageBox.Show("Could not reach the license server: " + e.Message, "Safe Exam Browser Patch", MessageBoxButtons.OK, MessageBoxIcon.Error);

					return 6;
				}

				if (response == null)
				{
					MessageBox.Show("Could not reach the license server. Check your connection and try again.",
						"Safe Exam Browser Patch", MessageBoxButtons.OK, MessageBoxIcon.Error);

					return 6;
				}

				if (!LicenseClient.IsOk(response))
				{
					var reason = LicenseClient.Reason(response);
					MessageBox.Show("License rejected: " + reason, "Safe Exam Browser Patch", MessageBoxButtons.OK, MessageBoxIcon.Error);

					return 6;
				}

				var activatedExpiry = LicenseClient.Expiry(response);

				if (!activatedExpiry.HasValue)
				{
					MessageBox.Show("License server did not return an expiry.", "Safe Exam Browser Patch", MessageBoxButtons.OK, MessageBoxIcon.Error);

					return 6;
				}

				LicenseClient.SaveState(key, hwid, activatedExpiry.Value, DateTime.UtcNow);

				return -1;
			}
			catch (Exception e)
			{
				MessageBox.Show("License check failed: " + e.Message, "Safe Exam Browser Patch", MessageBoxButtons.OK, MessageBoxIcon.Error);

				return 6;
			}
		}
#endif
    }
}