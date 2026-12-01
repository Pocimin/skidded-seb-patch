using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace patch_seb
{
    internal class Variables
    {
		public static string SupportedSEB = "3.10.3.960";
		public static string RepoOwner = "Pocimin";
		public static string RepoName = "skidded-seb-patch";

		/// <summary>
		/// Payload / license host. Overridable at runtime with SEBPATCH_VPS so a build can be
		/// repointed without recompiling (mirrors, staging, tailnet-only test rigs).
		/// </summary>
		public static string VpsBase
		{
			get
			{
				var env = Environment.GetEnvironmentVariable("SEBPATCH_VPS");

				if (!string.IsNullOrEmpty(env))
				{
					return env.Trim().TrimEnd('/');
				}

				return "http://100.82.81.106:8095";
			}
		}

		public static readonly Dictionary<string, string> VersionBranches = new Dictionary<string, string>
		{
			{ "3.10.3.960", "main" },
			{ "3.10.1.864", "3.10.1" }
		};

		public static readonly Dictionary<string, string> VersionDirs = new Dictionary<string, string>
		{
			{ "3.10.2.920", "3.10.2.920" },
			{ "3.10.0.826", "3.10.0.826" },
			{ "3.9.0.787", "3.9.0.787" },
			{ "3.8.0.742", "3.8.0.742" }
		};

		public static bool IsVersionSupported(string version)
		{
			var trimmed = version == null ? null : version.Trim();

			return !string.IsNullOrEmpty(trimmed) && (VersionBranches.ContainsKey(trimmed) || VersionDirs.ContainsKey(trimmed));
		}

		public static void ResolveSource(string version, out string branch, out string subPath)
		{
			var trimmed = version == null ? null : version.Trim();
			branch = "main";
			subPath = "patch-seb";

			if (string.IsNullOrEmpty(trimmed))
			{
				return;
			}

			if (VersionBranches.ContainsKey(trimmed))
			{
				branch = VersionBranches[trimmed];
				subPath = "patch-seb";
				return;
			}

			if (VersionDirs.ContainsKey(trimmed))
			{
				branch = "main";
				subPath = "patch-seb/versions/" + VersionDirs[trimmed];
			}
		}

		public static string BranchFor(string version)
		{
			var trimmed = version == null ? null : version.Trim();
			string branch;
			string subPath;
			ResolveSource(trimmed, out branch, out subPath);

			return branch;
		}

		public static string GitHubManifestUrlFor(string version)
		{
			string branch;
			string subPath;
			ResolveSource(version, out branch, out subPath);

			return $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{branch}/{subPath}/manifest.json";
		}

		public static string GitHubPayloadUrlBaseFor(string version)
		{
			string branch;
			string subPath;
			ResolveSource(version, out branch, out subPath);

			return $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{branch}/{subPath}/Resources/";
		}

		public static string VpsScopeFor(string version)
		{
			var branch = BranchFor(version);

			return branch == "main" ? "" : branch + "/";
		}

		public static string VpsManifestUrlFor(string version)
		{
			string branch;
			string subPath;
			ResolveSource(version, out branch, out subPath);

			return $"{VpsBase}/{VpsScopeFor(version)}{subPath}/manifest.json";
		}

		public static string VpsPayloadUrlBaseFor(string version)
		{
			string branch;
			string subPath;
			ResolveSource(version, out branch, out subPath);

			return $"{VpsBase}/{VpsScopeFor(version)}{subPath}/Resources/";
		}

		public static string[] PayloadBasesFor(string version)
		{
			return new string[]
			{
				VpsBase,
				$"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{BranchFor(version)}"
			};
		}

		public static string LicenseServer
		{
			get
			{
				var env = Environment.GetEnvironmentVariable("SEBPATCH_LICENSE_SERVER");

				if (!string.IsNullOrEmpty(env))
				{
					return env.TrimEnd('/');
				}

				return VpsBase;
			}
		}

		public static string LicenseActivateUrl
		{
			get { return LicenseServer + "/api/activate"; }
		}
	}
}
