/*
 * Copyright (c) 2025 ETH Zürich, IT Services
 * 
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/.
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace SafeExamBrowser.Monitoring
{
	/// <summary>
	/// Non-kiosk fork: three- and four-finger touchpad gestures are interpreted by the precision touchpad driver and the
	/// shell (<c>explorer.exe</c>), never by a keyboard or mouse hook, so a hook cannot suppress them. The only reliable
	/// way to make them stop is to turn the gestures off in the per-user precision touchpad configuration while the
	/// session is locked and to put the previous configuration back when it is unlocked again.
	///
	/// The pre-lock configuration is written to a snapshot file before the first change. If the process dies while the
	/// gestures are disabled, the snapshot is still on disk and <see cref="RestoreIfStale"/> puts it back at the next
	/// start, and at the latest when SEB is started again.
	/// </summary>
	public static class TouchpadGuard
	{
		private const string LogFileName = "sebtouchpad.log";

		private const string GestureKey = @"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad";
		private const string DriverKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\PrecisionTouchPad";

		/// <summary>
		/// Values owned by the gestures which can leave the SEB window: three/four-finger slides (virtual desktops,
		/// task view, desktop switch) and the corresponding taps (search, action center, notification center).
		/// Pinch zoom and two-finger scrolling are intentionally left alone.
		/// </summary>
		private static readonly string[] BlockedValues =
		{
			"ThreeFingerSlideEnabled",
			"FourFingerSlideEnabled",
			"ThreeFingerTapEnabled",
			"FourFingerTapEnabled",
			"SwipeLeft",
			"SwipeRight",
			"SwipeUp",
			"SwipeDown"
		};

		private static readonly object sync = new object();
		private static List<SnapshotEntry> active;
		private static bool restored;

		private static string SnapshotPath
		{
			get
			{
				var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "sebunlock");

				try
				{
					Directory.CreateDirectory(root);
				}
				catch
				{
					root = Path.GetTempPath();
				}

				return Path.Combine(root, "touchpad-state.txt");
			}
		}

		private static string LogPath
		{
			get { return Path.Combine(Path.GetTempPath(), LogFileName); }
		}

		/// <summary>
		/// Disables the escaping gestures and records their previous state. Idempotent: the snapshot is only taken while
		/// no snapshot is active, so a second call cannot overwrite the original values with the blocked ones.
		/// </summary>
		public static void Block()
		{
			lock (sync)
			{
				try
				{
					if (active == null)
					{
						active = Capture();
						WriteSnapshot(active);
						Log($"captured {active.Count} value(s) before blocking.");
					}

					foreach (var path in new[] { GestureKey, DriverKey })
					{
						foreach (var name in BlockedValues)
						{
							WriteValue(path, name, 0);
						}
					}

					Log("three- and four-finger gestures disabled.");
				}
				catch (Exception e)
				{
					Log("block failed: " + e.Message);
				}
			}
		}

		/// <summary>
		/// Puts the recorded configuration back and removes the snapshot. Safe to call when nothing is blocked.
		/// </summary>
		public static void Restore()
		{
			lock (sync)
			{
				try
				{
					var entries = active ?? ReadSnapshot();

					if (entries == null)
					{
						return;
					}

					foreach (var entry in entries)
					{
						if (entry.Existed)
						{
							WriteValue(entry.Path, entry.Name, entry.Value);
						}
						else
						{
							DeleteValue(entry.Path, entry.Name);
						}
					}

					active = null;
					restored = true;

					try
					{
						if (File.Exists(SnapshotPath))
						{
							File.Delete(SnapshotPath);
						}
					}
					catch
					{
						// A leftover snapshot would be restored again on the next start, which is harmless.
					}

					Log($"restored {entries.Count} value(s).");
				}
				catch (Exception e)
				{
					Log("restore failed: " + e.Message);
				}
			}
		}

		/// <summary>
		/// Restores a snapshot left behind by a previous process which died while the gestures were disabled. Called once
		/// when the monitoring assembly is first touched, so a crash cannot leave the user without touchpad gestures.
		/// </summary>
		public static void RestoreIfStale()
		{
			lock (sync)
			{
				if (restored || active != null)
				{
					return;
				}

				if (File.Exists(SnapshotPath))
				{
					Log("stale snapshot found, restoring.");
					Restore();
				}
			}
		}

		private static List<SnapshotEntry> Capture()
		{
			var entries = new List<SnapshotEntry>();

			foreach (var path in new[] { GestureKey, DriverKey })
			{
				using (var key = Registry.CurrentUser.OpenSubKey(path, false))
				{
					foreach (var name in BlockedValues)
					{
						var entry = new SnapshotEntry { Path = path, Name = name };

						if (key != null)
						{
							var raw = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);

							if (raw is int)
							{
								entry.Existed = true;
								entry.Value = (int) raw;
							}
						}

						entries.Add(entry);
					}
				}
			}

			return entries;
		}

		private static void WriteValue(string path, string name, int value)
		{
			using (var key = Registry.CurrentUser.CreateSubKey(path))
			{
				if (key != null)
				{
					key.SetValue(name, value, RegistryValueKind.DWord);
				}
			}
		}

		private static void DeleteValue(string path, string name)
		{
			using (var key = Registry.CurrentUser.OpenSubKey(path, true))
			{
				if (key != null)
				{
					try
					{
						key.DeleteValue(name, false);
					}
					catch (Exception e)
					{
						Log($"could not delete {name}: {e.Message}");
					}
				}
			}
		}

		private static void WriteSnapshot(List<SnapshotEntry> entries)
		{
			var text = new StringBuilder();

			foreach (var entry in entries)
			{
				text.AppendLine($"{entry.Path}|{entry.Name}|{(entry.Existed ? 1 : 0)}|{entry.Value}");
			}

			File.WriteAllText(SnapshotPath, text.ToString(), Encoding.UTF8);
		}

		private static List<SnapshotEntry> ReadSnapshot()
		{
			if (!File.Exists(SnapshotPath))
			{
				return null;
			}

			var entries = new List<SnapshotEntry>();

			foreach (var line in File.ReadAllLines(SnapshotPath, Encoding.UTF8))
			{
				var parts = line.Split('|');

				if (parts.Length != 4)
				{
					continue;
				}

				int value;

				entries.Add(new SnapshotEntry
				{
					Path = parts[0],
					Name = parts[1],
					Existed = parts[2] == "1",
					Value = int.TryParse(parts[3], out value) ? value : 0
				});
			}

			return entries.Count > 0 ? entries : null;
		}

		private static void Log(string message)
		{
			try
			{
				File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
			}
			catch
			{
				// Diagnostics must never break the toggle.
			}
		}

		private class SnapshotEntry
		{
			public bool Existed { get; set; }
			public string Name { get; set; }
			public string Path { get; set; }
			public int Value { get; set; }
		}
	}
}
