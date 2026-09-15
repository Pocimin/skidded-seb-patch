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
		public static string RepoBranch = "main";
		public static string RepoOwner = "Pocimin";
		public static string RepoName = "skidded-seb-patch";
		public static string ManifestUrl = $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{RepoBranch}/patch-seb/manifest.json";
		public static string PayloadUrlBase = $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{RepoBranch}/patch-seb/Resources/";
	}
}
