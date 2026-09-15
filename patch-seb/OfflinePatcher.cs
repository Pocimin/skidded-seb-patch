using patch_seb.Properties;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace patch_seb
{
	public partial class OfflinePatcher : Form
	{
		public static string installation = "";
		public static bool isBackup;
		public static bool started = false;
		public static bool alreadyPatched = false;
		public static bool is64bits = false;
		public static string SEBPath = "";
		public static int something = 0;
		public static bool isCert;
		public static string installVersion = "";
		public OfflinePatcher()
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

		private void button1_Click(object sender, EventArgs e)
        {
			installation = partitionComboBox.SelectedItem.ToString();
			selectedinstallation.Text = $"Selected Installation: {installation}";
			AddLog($"[INFO] Selected {installation}");
			groupBox2.Enabled = true;
			button2.Enabled = true;
			if (File.Exists(installation + @"Windows\SysWOW64\cmd.exe"))
			{
				AddLog($"[INFO] Detected x64 installation on {installation}.");
				is64bits = true;
			}
			else
			{
				AddLog($"[INFO] Detected x86 installation on {installation}.");
			}
			FileVersionInfo SEBVersion = FileVersionInfo.GetVersionInfo(installation + @"Program Files\SafeExamBrowser\Application\SafeExamBrowser.exe");
			FileVersionInfo SEBDLLVersion = FileVersionInfo.GetVersionInfo(installation + @"Program Files\SafeExamBrowser\Application\SafeExamBrowser.Configuration.dll");

			if (Variables.IsVersionSupported(SEBVersion.FileVersion))
			{
				installVersion = SEBVersion.FileVersion;
			}
			else if (Variables.IsVersionSupported(SEBVersion.ProductVersion))
			{
				installVersion = SEBVersion.ProductVersion;
			}

			if (installVersion == "")
			{
				AddLog($"[ERROR] Unsupported Safe Exam Browser version {SEBVersion.FileVersion} on {installation} - nothing will be touched.");
				button2.Enabled = false;
				return;
			}

			if (Variables.BranchFor(installVersion) != "main")
			{
				AddLog($"[INFO] Target SEB {installVersion} - payloads will come from the '{Variables.BranchFor(installVersion)}' release on GitHub.");
			}

			if (SEBDLLVersion.ProductVersion == "1.0.0.0" || string.Equals(SEBVersion.ProductVersion, installVersion, StringComparison.OrdinalIgnoreCase)) // Somehow the patched version string differs from the official version string.
			{
				alreadyPatched = true;
				isBackup = false;
				checkBox1.Enabled = false;
				button2.Text = "PATCH AGAIN/UPDATE";
				AddLog($"READY TO UPDATE/PATCH AGAIN {installation}.");
			}
			else
			{
				AddLog($"READY TO PATCH {installation}.");
			}
			started = false;
		}

        private void OfflinePatcher_Load(object sender, EventArgs e)
        {
			#if DEBUG
				AddLog("Safe Exam Browser Offline Patch (Debug/Beta) v" + Application.ProductVersion + " (Safe Exam Browser v" + Variables.SupportedSEB + ")");
			#else
				AddLog("Safe Exam Browser Offline Patch v" + Application.ProductVersion + " (Safe Exam Browser v" + Variables.SupportedSEB + ")");
			#endif
			AddLog("");
			partitionComboBox.Items.Clear();
			AddLog("[INFO] Searching for suitable partitions...");
			DriveInfo[] allDrives = DriveInfo.GetDrives();
			foreach (DriveInfo drive in allDrives)
			{
				if (drive.IsReady && drive.Name != @"X:\" && File.Exists(drive.Name + @"Program Files\SafeExamBrowser\Application\SafeExamBrowser.exe"))
				{
					FileVersionInfo SEBVersion = FileVersionInfo.GetVersionInfo(drive.Name + @"Program Files\SafeExamBrowser\Application\SafeExamBrowser.exe");
					FileVersionInfo SEBDLLVersion = FileVersionInfo.GetVersionInfo(drive.Name + @"Program Files\SafeExamBrowser\Application\SafeExamBrowser.Configuration.dll");
					if (!Variables.IsVersionSupported(SEBVersion.FileVersion) && !Variables.IsVersionSupported(SEBVersion.ProductVersion))
					{
						AddLog($"[WARNING] Partition {drive.Name} contains unsupported Safe Exam Browser version, not adding to the list.");
					}
					else if (drive.Name + @"Windows" == Environment.GetFolderPath(Environment.SpecialFolder.Windows) || drive.Name + @"windows" == Environment.GetFolderPath(Environment.SpecialFolder.Windows))
					{
						AddLog($"[WARNING] Partition {drive.Name} is an online image, not adding to the list.");
					}
					else if (SEBDLLVersion.ProductVersion == "1.0.0.0" || SEBVersion.ProductVersion == (Variables.IsVersionSupported(SEBVersion.FileVersion) ? SEBVersion.FileVersion : (Variables.IsVersionSupported(SEBVersion.ProductVersion) ? SEBVersion.ProductVersion : ""))) // Somehow the patched version string differs from the official version string.
					{
						AddLog($"[WARNING] Partition {drive.Name} contains an already patched Safe Exam Browser, adding to the list anyway.");
						string label = $"{drive.Name}";
						partitionComboBox.Items.Add(label);
					}
					else
					{
						AddLog($"[INFO] Partition {drive.Name} contains a supported Safe Exam Browser version, adding to the list.");
						string label = $"{drive.Name}";
						partitionComboBox.Items.Add(label);
					}
				}
				else
				{
					AddLog($"[WARNING] Partition {drive.Name} doesn't contain an installed Safe Exam Browser version or is not formatted correctly, not adding to the list.");
				}
			}

			if (partitionComboBox.Items.Count > 0)
			{
				AddLog($"[INFO] Found {partitionComboBox.Items.Count} partitions suitable for the patch.");
				partitionComboBox.SelectedIndex = 0;
			}
			else
			{
				AddLog("[ERROR] Found 0 partitions suitable for the patch.");
				button1.Enabled = false;
			}
		}

        private void button2_Click(object sender, EventArgs e)
        {
			SEBPath = installation + @"Program Files\SafeExamBrowser\Application\";
			if (alreadyPatched)
			{
				var dialog = MessageBox.Show("An already patched Safe Exam Browser has been found. Are you sure to continue?", "Safe Exam Browser Offline Patch", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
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
		private void PatchThread()
		{
			var set = PayloadProvider.GetPayloads(is64bits, installVersion, AddLog);

			if (set == null)
			{
				AddLog("[ABORT] Cannot supply payloads for SEB " + installVersion + ": they must be fetched from GitHub, but there is no internet (the embedded fallback only matches SEB " + Variables.SupportedSEB + "). Nothing was changed.");
				button2.Text = "PATCH FAILED";
				started = false;

				return;
			}

			if (isBackup)
			{
				try
				{
					PatchEngine.BackupSideFiles(SEBPath, set, AddLog);
				}
				catch (Exception ex)
				{
					AddLog("[ERROR] " + ex.Message);

					return;
				}
			}
			try
			{
				if (PatchEngine.IsSebRunning())
				{
					AddLog("[INFO] Safe Exam Browser is currently running - it will be closed so files can be replaced.");
					PatchEngine.KillRunningSeb(AddLog);
				}

				PatchEngine.WriteFiles(SEBPath, set, AddLog);
				if (isCert)
				{
					// Load offline registry
					ProcessStartInfo load = new ProcessStartInfo
					{
						FileName = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\System32\reg.exe",
						Arguments = $@"load HKLM\OFFSOFTWARE {installation}Windows\System32\config\software",
						CreateNoWindow = true,
						WindowStyle = ProcessWindowStyle.Hidden
					};
					Process.Start(load).WaitForExit();
					// Add certificate to offline registry
					File.WriteAllText(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\Temp\SEB.reg", Resources.cert_offline);
					ProcessStartInfo info = new ProcessStartInfo
					{
						FileName = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\regedit.exe",
						Arguments = $@"/s {Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\Temp\SEB.reg"}",
						CreateNoWindow = true,
						WindowStyle = ProcessWindowStyle.Hidden
					};
					Process.Start(info).WaitForExit();
					File.Delete(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\Temp\SEB.reg");
					// Unload offline registry
					ProcessStartInfo unload = new ProcessStartInfo
					{
						FileName = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + @"\System32\reg.exe",
						Arguments = $@"unload HKLM\OFFSOFTWARE",
						CreateNoWindow = true,
						WindowStyle = ProcessWindowStyle.Hidden
					};
					Process.Start(unload).WaitForExit();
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

				AddLog($"PATCHING DONE ON {installation}. (payload build {set.PayloadVersion}, source: {(set.FromCloud ? "GitHub" : "embedded fallback")})");
				button2.Text = "PATCH DONE";
			}
			catch (Exception ex)
			{
				AddLog("[ERROR] " + ex.Message);
			}
		}

        private void label1_Click(object sender, EventArgs e)
        {
			if (something == 4)
			{
				something = 0;
				#if DEBUG
					MessageBox.Show("Safe Exam Browser Offline Patch (Debug/Beta) v" + Application.ProductVersion + "\nFor Safe Exam Browser version " + Variables.SupportedSEB + "\nCreated with love by rexnjordy\n\nBecause Freedom is a right, respect it.", "Safe Exam Browser Patch", MessageBoxButtons.OK, MessageBoxIcon.Information);
				#else
					MessageBox.Show("Safe Exam Browser Offline Patch v" + Application.ProductVersion + "\nFor Safe Exam Browser version " + Variables.SupportedSEB + "\nCreated with love by rexnjordy\n\nBecause Freedom is a right, respect it.", "Safe Exam Browser Patch", MessageBoxButtons.OK, MessageBoxIcon.Information);
				#endif
			}
			else
			{
				something++;
			}
		}
    }
}
