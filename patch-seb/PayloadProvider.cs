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
		private static readonly Dictionary<string, PayloadSet> cache = new Dictionary<string, PayloadSet>();

		public static string ResolveVersion(string detectedVersion)
		{
			var trimmed = detectedVersion == null ? null : detectedVersion.Trim();

			if (Variables.IsVersionSupported(trimmed))
			{
				return trimmed;
			}

			return Variables.SupportedSEB;
		}

		public static PayloadSet GetPayloads(bool is64bit, string detectedVersion, Action<string> log, bool allowCloud = true)
		{
			var arch = is64bit ? "x64" : "x86";
			var version = ResolveVersion(detectedVersion);
			var key = arch + "|" + version;

			if (cache.ContainsKey(key))
			{
				return cache[key];
			}

			var set = allowCloud ? TryDownloadSet(arch, version, log) : null;

			if (set == null && version.Equals(Variables.SupportedSEB, StringComparison.OrdinalIgnoreCase))
			{
				log("[FALLBACK] Falling back to the payloads embedded in this patcher.");
				set = CreateEmbeddedSet(arch, is64bit, version, log);
			}

			if (set == null)
			{
				log("[ABORT] No payload source is available for SEB " + version + " (no internet and the embedded payloads are only for SEB " + Variables.SupportedSEB + ").");
				return null;
			}

			cache[key] = set;

			return set;
		}

		/// <summary>
		/// Remote check used by the auto-updater: asks the payload host for the current manifest and
		/// returns the SHA-256 map without downloading any payload bytes. Returns null when the host
		/// is unreachable or does not describe the given version.
		/// </summary>
		public static Dictionary<string, string> FetchRemoteManifest(string arch, string version, Action<string> log)
		{
			var candidates = new[]
			{
				Variables.VpsManifestUrlFor(version),
				Variables.GitHubManifestUrlFor(version)
			};

			foreach (var url in candidates)
			{
				try
				{
					log("[CLOUD] Checking " + url);

					var manifest = new JavaScriptSerializer().Deserialize<ManifestData>(Encoding.UTF8.GetString(Variables.Fetch(url)));

					if (manifest == null || manifest.files == null || !manifest.files.ContainsKey(arch))
					{
						continue;
					}

					var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

					foreach (var entry in manifest.files[arch])
					{
						var sha = GetManifestSha(entry.Value);

						if (!string.IsNullOrEmpty(sha) && IsPayloadFileName(entry.Key))
						{
							map[entry.Key] = sha;
						}
					}

					if (map.Count > 0)
					{
						log("[CLOUD] Remote manifest lists " + map.Count + " payload file(s) for " + arch + " (" + url + ").");

						return map;
					}
				}
				catch (Exception e)
				{
					log("[CLOUD] Manifest unavailable at " + url + " (" + e.Message + ").");
				}
			}

			return null;
		}

		private static PayloadSet TryDownloadSet(string arch, string version, Action<string> log)
		{
			string branch;
			string subPath;

			Variables.ResolveSource(version, out branch, out subPath);

			var scope = Variables.VpsScopeFor(version);
			var tried = new List<string>();

			foreach (var baseUrl in Variables.PayloadBasesFor(version))
			{
				tried.Add(baseUrl);

				var set = TryBase(baseUrl, scope, subPath, arch, version, log);

				if (set != null)
				{
					return set;
				}
			}

			// Last resort: the repository's endpoint.txt, which is updated whenever the
			// quick tunnel gets a new hostname. Without this every baked-in URL is a time bomb.
			var discovered = Variables.DiscoverEndpoint();

			if (discovered != null && !tried.Contains(discovered))
			{
				log("[CLOUD] No configured host answered. Trying the published endpoint " + discovered + " ...");

				var set = TryBase(discovered, scope, subPath, arch, version, log);

				if (set != null)
				{
					return set;
				}
			}

			return null;
		}

		private static PayloadSet TryBase(string baseUrl, string scope, string subPath, string arch, string version, Action<string> log)
		{
			var manifestUrl = baseUrl + "/" + scope + subPath + "/manifest.json";
			var payloadBase = baseUrl + "/" + scope + subPath + "/Resources/";

			try
			{
				log("[CLOUD] Fetching payload manifest for SEB " + version + " ...");
				log("[CLOUD] " + manifestUrl);

				var manifest = new JavaScriptSerializer().Deserialize<ManifestData>(Encoding.UTF8.GetString(Variables.Fetch(manifestUrl)));

				if (manifest == null || manifest.files == null || !manifest.files.ContainsKey(arch))
				{
					log("[CLOUD] Manifest is missing the '" + arch + "' section.");
					return null;
				}

				var set = new PayloadSet
				{
					Arch = arch,
					PayloadVersion = string.IsNullOrEmpty(manifest.supportedSEB) ? version : manifest.supportedSEB,
					FromCloud = true
				};

				foreach (var entryName in manifest.files[arch].Keys)
				{
					if (!IsPayloadFileName(entryName))
					{
						continue;
					}

					var url = payloadBase + arch + "/" + entryName;
					log("[CLOUD] Downloading " + entryName + " ...");

					var data = Variables.Fetch(url);

					if (data == null || data.Length == 0)
					{
						log("[CLOUD] " + entryName + " came back empty.");
						return null;
					}

					var expectSha = GetManifestSha(manifest.files[arch][entryName]);
					var actualSha = PatchEngine.Sha256(data);

					if (!string.IsNullOrEmpty(expectSha) && !string.Equals(expectSha, actualSha, StringComparison.OrdinalIgnoreCase))
					{
						log("[CLOUD] " + entryName + " failed the SHA-256 verification against the manifest.");
						return null;
					}

					set.Files.Add(new PayloadFile { Name = entryName, Data = data, Sha256 = actualSha });
					log("[CLOUD] " + entryName + " OK (" + data.Length + " bytes, SHA-256 verified).");
				}

				if (set.Files.Count == 0)
				{
					log("[CLOUD] Manifest listed no payload files.");
					return null;
				}

				log("[CLOUD] Payload set v" + set.PayloadVersion + " (" + arch + ", " + set.Files.Count + " files) ready from " + baseUrl);

				return set;
			}
			catch (Exception e)
			{
				log("[CLOUD] Not available from " + baseUrl + " (" + e.Message + ").");

				return null;
			}
		}

		private static bool IsPayloadFileName(string name)
		{
			if (name == null || !name.ToLower().StartsWith("safeexambrowser", StringComparison.Ordinal))
			{
				return false;
			}

			return name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
		}

		private static string GetManifestSha(Dictionary<string, object> entry)
		{
			if (entry != null && entry.ContainsKey("sha256") && entry["sha256"] != null)
			{
				return entry["sha256"].ToString();
			}

			return null;
		}

		private static PayloadSet CreateEmbeddedSet(string arch, bool is64bit, string version, Action<string> log)
		{
			if (!version.Equals(Variables.SupportedSEB, StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}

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

			log("[FALLBACK] Embedded payload set (" + arch + ", " + set.Files.Count + " files) ready.");

			return set;
		}
	}
}
