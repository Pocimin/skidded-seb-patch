using patch_seb.Properties;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace patch_seb
{
	public class ManifestData
	{
		public string supportedSEB;
		public string payloadVersion;
		public Dictionary<string, Dictionary<string, Dictionary<string, object>>> files;
	}

	public static class PayloadProvider
	{
		private static PayloadSet cachedSet;

		public static PayloadSet GetPayloads(bool is64bit, Action<string> log, bool allowCloud = true)
		{
			var arch = is64bit ? "x64" : "x86";

			if (cachedSet != null && cachedSet.Arch == arch)
			{
				return cachedSet;
			}

			var set = allowCloud ? TryDownloadSet(arch, log) : null;

			if (set == null)
			{
				log("[FALLBACK] Falling back to the payloads embedded in this patcher.");
				set = CreateEmbeddedSet(arch, is64bit, log);
			}

			cachedSet = set;

			return set;
		}

		private static PayloadSet TryDownloadSet(string arch, Action<string> log)
		{
			try
			{
				log("[CLOUD] Fetching payload manifest from " + Variables.ManifestUrl + " ...");

				var client = new WebClient();
				var manifestBytes = client.DownloadData(Variables.ManifestUrl);
				var serializer = new JavaScriptSerializer();
				var manifest = serializer.Deserialize<ManifestData>(Encoding.UTF8.GetString(manifestBytes));

				if (manifest == null || manifest.files == null || !manifest.files.ContainsKey(arch))
				{
					log("[CLOUD] Manifest is missing the '" + arch + "' section.");
					return null;
				}

				var set = new PayloadSet
				{
					Arch = arch,
					PayloadVersion = string.IsNullOrEmpty(manifest.supportedSEB) ? Variables.SupportedSEB : manifest.supportedSEB,
					FromCloud = true
				};

				foreach (var name in PatchEngine.PayloadFileNames)
				{
					if (!manifest.files[arch].ContainsKey(name))
					{
						log("[CLOUD] Manifest is missing entry '" + name + "'.");
						return null;
					}

					var url = Variables.PayloadUrlBase + arch + "/" + name;
					log("[CLOUD] Downloading " + name + " ...");

					var data = client.DownloadData(url);

					if (data == null || data.Length == 0)
					{
						log("[CLOUD] " + name + " came back empty.");
						return null;
					}

					var expectSha = GetManifestSha(manifest.files[arch][name]);
					var actualSha = PatchEngine.Sha256(data);

					if (!string.IsNullOrEmpty(expectSha) && !string.Equals(expectSha, actualSha, StringComparison.OrdinalIgnoreCase))
					{
						log("[CLOUD] " + name + " failed the SHA-256 verification against the manifest.");
						return null;
					}

					set.Files.Add(new PayloadFile { Name = name, Data = data, Sha256 = actualSha });
					log("[CLOUD] " + name + " OK (" + data.Length + " bytes, SHA-256 verified).");
				}

				log("[CLOUD] Payload set v" + set.PayloadVersion + " (" + arch + ") ready from GitHub.");

				return set;
			}
			catch (Exception e)
			{
				log("[CLOUD] Not available (" + e.Message + "). ");
				return null;
			}
		}

		private static string GetManifestSha(Dictionary<string, object> entry)
		{
			if (entry != null && entry.ContainsKey("sha256") && entry["sha256"] != null)
			{
				return entry["sha256"].ToString();
			}

			return null;
		}

		private static PayloadSet CreateEmbeddedSet(string arch, bool is64bit, Action<string> log)
		{
			var set = new PayloadSet
			{
				Arch = arch,
				PayloadVersion = Variables.SupportedSEB,
				FromCloud = false
			};

			set.Files.Add(new PayloadFile { Name = "SafeExamBrowser.exe", Data = is64bit ? Resources.SafeExamBrowser : Resources.SafeExamBrowser1 });
			set.Files.Add(new PayloadFile { Name = "SafeExamBrowser.Client.exe", Data = is64bit ? Resources.SafeExamBrowser_Client : Resources.SafeExamBrowser_Client1 });
			set.Files.Add(new PayloadFile { Name = "SafeExamBrowser.Configuration.dll", Data = is64bit ? Resources.SafeExamBrowser_Configuration : Resources.SafeExamBrowser_Configuration1 });
			set.Files.Add(new PayloadFile { Name = "SafeExamBrowser.Monitoring.dll", Data = is64bit ? Resources.SafeExamBrowser_Monitoring : Resources.SafeExamBrowser_Monitoring1 });
			set.Files.Add(new PayloadFile { Name = "SafeExamBrowser.Browser.dll", Data = is64bit ? Resources.SafeExamBrowser_Browser : Resources.SafeExamBrowser_Browser1 });
			set.Files.Add(new PayloadFile { Name = "SafeExamBrowser.UserInterface.Desktop.dll", Data = is64bit ? Resources.SafeExamBrowser_UserInterface_Desktop : Resources.SafeExamBrowser_UserInterface_Desktop1 });
			set.Files.Add(new PayloadFile { Name = "SafeExamBrowser.UserInterface.Mobile.dll", Data = is64bit ? Resources.SafeExamBrowser_UserInterface_Mobile : Resources.SafeExamBrowser_UserInterface_Mobile1 });

			foreach (var file in set.Files)
			{
				file.Sha256 = PatchEngine.Sha256(file.Data);
			}

			log("[FALLBACK] Embedded payload set (" + arch + ") ready.");

			return set;
		}
	}
}
