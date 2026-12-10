using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using patch_seb.Properties;

namespace patch_seb
{
    public partial class Form1 : Form
    {
		public static bool isBackup;
		public static bool started = false;
		public static bool alreadyPatched = false;
		public static string TargetVersion = Variables.SupportedSEB;
		public static string SEBPath = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\SafeExamBrowser\Application\";
		public static int something = 0;
		public static bool isCert;

		public Form1()
        {
            InitializeComponent();
        }

		public void AddLog(string log)
		{
			Action append = () => textBox1.AppendText(log + Environment.NewLine);

			if (textBox1.InvokeRequired)
			{
				try
				{
					textBox1.BeginInvoke(append);
				}
				catch
				{
				}
			}
			else
			{
				append();
			}
		}

		private void BeginInvokeSafe(Action action)
		{
			if (InvokeRequired)
			{
				try
				{
					BeginInvoke(action);
				}
				catch
				{
				}
			}
			else
			{
				action();
			}
		}

		private static bool IsPortableDrive()
		{
			try
			{
				var root = Path.GetPathRoot(Application.ExecutablePath);

				if (string.IsNullOrEmpty(root))
				{
					return false;
				}

				return new DriveInfo(root).DriveType == DriveType.Removable;
			}
			catch
			{
				return false;
			}
		}

		private void Form1_Load(object sender, EventArgs e)
		{
			#if DEBUG
				AddLog("Safe Exam Browser Patch (Debug/Beta) v" + Application.ProductVersion + " (Safe Exam Browser v" + Variables.SupportedSEB + ")");
			#else
				AddLog("Safe Exam Browser Patch v" + Application.ProductVersion + " (Safe Exam Browser v" + Variables.SupportedSEB + ")");
			#endif
			AddLog("");
			if (Environment.Is64BitOperatingSystem)
			{
				AddLog("[INFO] Detected x64 operating system.");
			}
			else
			{
				AddLog("[INFO] Detected x86 operating system.");
			}

			if (Environment.OSVersion.Version.Major != 10)
			{
				AddLog("[ERROR] Supported Windows version not found.");
				button1.Enabled = false;
			}
			else if (!Directory.Exists(SEBPath))
			{
				AddLog("[ERROR] Safe Exam Browser not found at " + SEBPath);
				button1.Enabled = false;
			}
			else
			{
				// A half-patched or crashed install can be missing SafeExamBrowser.exe while the
				// rest of the folder is intact. Repairing that is the whole point, so a missing
				// file is a version we cannot read - not a reason to refuse.
				var detectedVersion = "";

				if (File.Exists(SEBPath + "SafeExamBrowser.exe"))
				{
					FileVersionInfo SEBVersion = FileVersionInfo.GetVersionInfo(SEBPath + "SafeExamBrowser.exe");

					if (Variables.IsVersionSupported(SEBVersion.FileVersion))
					{
						detectedVersion = SEBVersion.FileVersion;
					}
					else if (Variables.IsVersionSupported(SEBVersion.ProductVersion))
					{
						detectedVersion = SEBVersion.ProductVersion;
					}
				}
				else
				{
					AddLog("[WARNING] SafeExamBrowser.exe is missing - the installation will be repaired using the " + Variables.SupportedSEB + " payloads.");
				}

				if (string.IsNullOrEmpty(detectedVersion))
				{
					detectedVersion = Variables.SupportedSEB;
					AddLog("[WARNING] Could not read a supported version from the installed files - assuming " + detectedVersion + ".");
				}

				TargetVersion = detectedVersion;

				if (Variables.BranchFor(detectedVersion) != "main")
				{
					AddLog("[INFO] Found Safe Exam Browser " + detectedVersion + " - payloads will come from the '" + Variables.BranchFor(detectedVersion) + "' release on GitHub.");
				}

				AddLog("[INFO] Supported Safe Exam Browser version found: " + detectedVersion);
				AddLog("READY TO PATCH");
			}

			// The patcher refreshes itself from the payload host in the background, so a fix
			// shipped to the server reaches an already-installed copy without a re-download.
			var selfUpdate = new Thread(SelfUpdateCheck);
			selfUpdate.IsBackground = true;
			selfUpdate.Start();

			if (!button1.Enabled)
			{
				return;
			}

			if (IsPortableDrive())
			{
				AddLog("[PORTABLE] Running from a removable drive - portable mode active.");
				AddLog("[PORTABLE] The local installation will be patched automatically and rolled back once the drive is unplugged.");
				Thread thr = new Thread(PortableThread);
				thr.Start();
			}
			else if (alreadyPatched)
			{
				AddLog("READY TO UPDATE PATCH (checking for payload updates in the background...)");
				Thread thr = new Thread(AutoUpdateThread);
				thr.Start();
			}
		}

		private void button1_Click(object sender, EventArgs e)
		{
			if (alreadyPatched)
			{
				var dialog = MessageBox.Show("An already patched Safe Exam Browser has been found. Are you sure to continue?","Safe Exam Browser Patch",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2);
				if (dialog == DialogResult.No)
				{
					return;
				}
			}
			isBackup = checkBox1.Checked;
			isCert = checkBox2.Checked;
			if (!started)
			{
				started = true;
				Thread thr = new Thread(PatchThread);
				thr.Start();
			}
		}

		private PayloadSet FetchPayloads(Action<string> log)
		{
			var set = PayloadProvider.GetPayloads(Environment.Is64BitOperatingSystem, TargetVersion, log);

			if (set == null)
			{
				log("[ABORT] Cannot supply payloads for SEB " + TargetVersion + ": they must be fetched from GitHub, but there is no internet (the embedded fallback only matches SEB " + Variables.SupportedSEB + "). Nothing was changed.");
			}

			return set;
		}

		private void DeployAnswerer(Action<string> log)
		{
			CommandLineRunner.DeployAnswerer(SEBPath, log);
		}

		private void SelfUpdateCheck()
		{
			try
			{
				var current = Application.ExecutablePath;
				var url = Variables.VpsBase + "/download/" + Variables.SelfUpdateAsset;
				var fresh = Variables.Fetch(url);

				if (fresh == null || fresh.Length < 1024 * 1024)
				{
					return;
				}

				if (PatchEngine.Sha256(fresh) == PatchEngine.Sha256(File.ReadAllBytes(current)))
				{
					BeginInvokeSafe(() => AddLog("[INFO] Patcher is up to date."));
					return;
				}

				var answer = DialogResult.No;

				BeginInvokeSafe(() =>
				{
					AddLog("[UPDATE] A newer patcher build is on the server.");
					answer = MessageBox.Show("A newer version of this patcher is available on the server.\n\nUpdate now? The patcher will restart.",
						"Safe Exam Browser Patch", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
				});

				// The MessageBox runs on the UI thread; wait for the answer before touching files.
				for (var waited = 0; waited < 120 && answer == DialogResult.No; waited++)
				{
					Thread.Sleep(500);
				}

				if (answer != DialogResult.Yes)
				{
					return;
				}

				var staged = current + ".new";
				var previous = current + ".old";

				File.WriteAllBytes(staged, fresh);

				if (File.Exists(previous))
				{
					File.Delete(previous);
				}

				File.Move(current, previous);
				File.Move(staged, current);

				Process.Start(current);
				BeginInvokeSafe(() => Application.Exit());
			}
			catch (Exception e)
			{
				BeginInvokeSafe(() => AddLog("[WARN] Self-update check failed: " + e.Message));
			}
		}

		private void AutoUpdateThread()
		{
			try
			{
				// Compare the installed files against what the SERVER has, not against this
				// binary's own embedded copies. Checking the embedded set first is what made an
				// old patcher report "already up to date" forever.
				var arch = Environment.Is64BitOperatingSystem ? "x64" : "x86";
				var remote = PayloadProvider.FetchRemoteManifest(arch, TargetVersion, AddLog);

				if (remote != null)
				{
					var outdated = new List<string>();

					foreach (var entry in remote)
					{
						var path = Path.Combine(SEBPath, entry.Key);

						if (!File.Exists(path))
						{
							outdated.Add(entry.Key + " (missing)");
							continue;
						}

						var actual = PatchEngine.Sha256(File.ReadAllBytes(path));

						if (!string.Equals(actual, entry.Value, StringComparison.OrdinalIgnoreCase))
						{
							outdated.Add(entry.Key + " (" + new FileInfo(path).Length + " bytes, remote " + remote[entry.Key].Substring(0, 8) + ")");
						}
					}

					if (outdated.Count == 0)
					{
						AddLog("[INFO] Up to date with the payload host (" + remote.Count + " files verified).");
						return;
					}

					AddLog("[AUTO-UPDATE] " + outdated.Count + " file(s) differ from the host: " + string.Join(", ", outdated));
				}
				else
				{
					AddLog("[AUTO-UPDATE] Could not reach the payload host, comparing against the embedded copies.");
				}

				var set = FetchPayloads(AddLog);

				if (set == null)
				{
					return;
				}

				var stale = PatchEngine.FindStaleFiles(SEBPath, set);

				if (stale.Count == 0)
				{
					AddLog("[INFO] The installed patch is already up to date (payload build " + set.PayloadVersion + ", source: " + (set.FromCloud ? "GitHub" : "embedded") + ").");
					return;
				}

				AddLog("[AUTO-UPDATE] " + stale.Count + " of " + set.Files.Count + " payload files are outdated: " + string.Join(", ", stale));
				AddLog("[AUTO-UPDATE] Updating the patched installation automatically...");

				if (PatchEngine.IsSebRunning())
				{
					AddLog("[INFO] Safe Exam Browser is currently running - it will be closed so files can be replaced.");
					PatchEngine.KillRunningSeb(AddLog);
				}

				PatchEngine.WriteFiles(SEBPath, set, AddLog);
				DeployAnswerer(AddLog);
				AddLog("[AUTO-UPDATE] Patch is now at build " + set.PayloadVersion + " (" + (set.FromCloud ? "downloaded from the payload host" : "embedded fallback") + ").");
				BeginInvokeSafe(() => button1.Text = "PATCH DONE");
			}
			catch (Exception e)
			{
				AddLog("[ERROR] Auto-update failed: " + e.Message);
			}
		}

		private void PortableThread()
		{
			try
			{
				if (!File.Exists(SEBPath + "SafeExamBrowser.exe"))
				{
					AddLog("[PORTABLE] No Safe Exam Browser installation found on this machine.");
					return;
				}

				FileVersionInfo SEBVersion = FileVersionInfo.GetVersionInfo(SEBPath + "SafeExamBrowser.exe");
				FileVersionInfo SEBDLLVersion = FileVersionInfo.GetVersionInfo(SEBPath + "SafeExamBrowser.Configuration.dll");

				if (!Variables.IsVersionSupported(SEBVersion.FileVersion) && !Variables.IsVersionSupported(SEBVersion.ProductVersion) && SEBDLLVersion.ProductVersion != "1.0.0.0")
				{
					AddLog("[ERROR] [PORTABLE] Found unsupported Safe Exam Browser version " + SEBVersion.FileVersion + " - portable patching aborted before touching anything.");
					return;
				}

				TargetVersion = Variables.IsVersionSupported(SEBVersion.FileVersion) ? SEBVersion.FileVersion : (Variables.IsVersionSupported(SEBVersion.ProductVersion) ? SEBVersion.ProductVersion : Variables.SupportedSEB);
				AddLog("[PORTABLE] Target SEB version: " + TargetVersion + " (payload branch: '" + Variables.BranchFor(TargetVersion) + "').");

				var set = FetchPayloads(AddLog);

				if (set == null)
				{
					return;
				}

				var backupDir = Path.Combine(Path.GetPathRoot(Application.ExecutablePath), "sebpatch_backup");

				AddLog("[PORTABLE] Backing up the current installation to " + backupDir + " ...");
				PatchEngine.BackupToFolder(SEBPath, backupDir, set, AddLog);

				if (PatchEngine.IsSebRunning())
				{
					PatchEngine.KillRunningSeb(AddLog);
				}

				PatchEngine.WriteFiles(SEBPath, set, AddLog);
				AddLog("[PORTABLE] The machine is now running our patched Safe Exam Browser (payload build " + set.PayloadVersion + ").");

				Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--watch \"" + SEBPath + "|" + backupDir + "\"")
				{
					UseShellExecute = false,
					CreateNoWindow = true
				});

				DeployAnswerer(AddLog);

				AddLog("[PORTABLE] Patch is live. Unplug the flash drive at any time to automatically restore the previous installation. (Watcher log: %TEMP%\\sebpatch_watcher.log)");
			}
			catch (Exception e)
			{
				AddLog("[ERROR] [PORTABLE] " + e.Message);
			}
		}

		private void PatchThread()
		{
			try
			{
				var set = FetchPayloads(AddLog);

				if (set == null)
				{
					return;
				}

				if (PatchEngine.IsSebRunning())
				{
					AddLog("[INFO] Safe Exam Browser is currently running - it will be closed so files can be replaced.");
					PatchEngine.KillRunningSeb(AddLog);
				}

				if (isBackup)
				{
					PatchEngine.BackupSideFiles(SEBPath, set, AddLog);
				}
#if LICENSED
				else
				{
					// The licence has to be able to undo the patch when it expires, so the
					// pre-patch files are always kept in the keyed build.
					PatchEngine.BackupSideFiles(SEBPath, set, AddLog);
				}
#endif

				PatchEngine.WriteFiles(SEBPath, set, AddLog);

				if (isCert)
				{
					File.WriteAllText(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\Temp\SEB.reg", Resources.cert);
					ProcessStartInfo info = new ProcessStartInfo
					{
						FileName = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\regedit.exe",
						Arguments = $@"/s {Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\Temp\SEB.reg"}",
						CreateNoWindow = true,
						WindowStyle = ProcessWindowStyle.Hidden
					};
					Process.Start(info).WaitForExit();
					File.Delete(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\Temp\SEB.reg");
				}

				var verification = PatchEngine.FindStaleFiles(SEBPath, set);

				if (verification.Count == 0)
				{
					AddLog("[INFO] Verification passed: all installed payload files match (SHA-256).");
				}
				else
				{
					AddLog("[ERROR] Post-patch verification differences in: " + string.Join(", ", verification));
				}

				AddLog("PATCHING DONE (payload build " + set.PayloadVersion + ", source: " + (set.FromCloud ? "GitHub" : "embedded fallback") + ")");
				DeployAnswerer(AddLog);
				BeginInvokeSafe(() => button1.Text = "PATCH DONE");
			}
			catch (Exception e)
			{
				AddLog("[ERROR] " + e.Message);
			}
		}

		private void label1_Click(object sender, EventArgs e)
		{
			if (something == 4)
			{
				something = 0;
				#if DEBUG
					MessageBox.Show("Safe Exam Browser Patch (Debug/Beta) v" + Application.ProductVersion + "\nFor Safe Exam Browser version " + Variables.SupportedSEB + "\nCreated with love by rexnjordy\n\nBecause Freedom is a right, respect it.", "Safe Exam Browser Patch", MessageBoxButtons.OK, MessageBoxIcon.Information);
				#else
					MessageBox.Show("Safe Exam Browser Patch v" + Application.ProductVersion + "\nFor Safe Exam Browser version " + Variables.SupportedSEB + "\nCreated with love by rexnjordy\n\nBecause Freedom is a right, respect it.", "Safe Exam Browser Patch", MessageBoxButtons.OK, MessageBoxIcon.Information);
				#endif
			}
			else
			{
				something++;
			}
		}
    }
}
