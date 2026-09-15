using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace patch_seb
{
    internal class Variables
    {
		public static string SupportedSEB = "3.10.2.920";
		public static string RepoOwner = "Pocimin";
		public static string RepoName = "skidded-seb-patch";

		public static readonly Dictionary<string, string> VersionBranches = new Dictionary<string, string>
		{
			{ "3.10.2.920", "main" },
			{ "3.10.1.864", "3.10.1" }
		};

		public static readonly Dictionary<string, string> VersionDirs = new Dictionary<string, string>
		{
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

		public static string ManifestUrlFor(string version)
		{
			string branch;
			string subPath;
			ResolveSource(version, out branch, out subPath);

			return $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{branch}/{subPath}/manifest.json";
		}

		public static string PayloadUrlBaseFor(string version)
		{
			string branch;
			string subPath;
			ResolveSource(version, out branch, out subPath);

			return $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{branch}/{subPath}/Resources/";
		}

		public static bool IsVersionSupported(string version)
		{
			return !string.IsNullOrEmpty(version) && VersionBranches.ContainsKey(version.Trim());
		}

		public static string BranchFor(string version)
		{
			var trimmed = version == null ? null : version.Trim();

			if (IsVersionSupported(trimmed))
			{
				return VersionBranches[trimmed];
			}

			return "main";
		}

		public static string ManifestUrl(string branch)
		{
			return $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{branch}/patch-seb/manifest.json";
		}

		public static string PayloadUrlBase(string branch)
		{
			return $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{branch}/patch-seb/Resources/";
		}
	}
}
