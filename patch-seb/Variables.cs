using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace patch_seb
{
	internal class Variables
	{
		public static string SupportedSEB = "3.10.3.960";
		public static string RepoOwner = "Pocimin";
		public static string RepoName = "skidded-seb-patch";

#if LICENSED
		public const string SelfUpdateAsset = "SEBPatcher-3.10.3.960-keyed.exe";
#else
		public const string SelfUpdateAsset = "SEBPatcher-3.10.3.960-keyless.exe";
#endif

		/// <summary>
		/// Secret used to sign the local license state. Not a security boundary on its own -
		/// anyone who decompiles the binary can read it - but it stops a text editor from
		/// turning a 3-day trial into a permanent one, which is the realistic attack here.
		/// </summary>
		public static string LicenseStateSecret
		{
			get
			{
				var env = Environment.GetEnvironmentVariable("SEBPATCH_STATE_SECRET");

				return string.IsNullOrEmpty(env) ? "nznt-4080-state-v2" : env;
			}
		}

		/// <summary>
		/// The quick tunnel gets a new hostname every time cloudflared restarts, so a baked-in
		/// URL is always a time bomb. endpoint.txt in the repository holds the current one; this
		/// reads it (through the GitHub credential, the repo is private) and returns a base URL.
		/// </summary>
		public static string DiscoverEndpoint()
		{
			// The repository copy first, then the host's own copy: a machine that can reach the
			// tailnet host can always learn the current tunnel URL even when GitHub auth is stale.
			var pointers = new[]
			{
				EndpointPointerUrl,
				VpsBaseCandidates[0] + "/endpoint.txt"
			};

			foreach (var url in pointers)
			{
				try
				{
					var text = Encoding.UTF8.GetString(Fetch(url)).Trim();

					if (text.StartsWith("http", StringComparison.OrdinalIgnoreCase))
					{
						return text.TrimEnd('/');
					}
				}
				catch
				{
				}
			}

			return null;
		}

		public static string EndpointPointerUrl
		{
			get { return $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/main/patch-seb/endpoint.txt"; }
		}

		/// <summary>

		/// reachable from any machine on the tailnet; the public tunnel is the fallback
		/// for machines that are not, and its hostname changes whenever cloudflared restarts.
		/// Override everything with SEBPATCH_VPS.
		/// </summary>
		public static readonly string[] DefaultVpsBases =
		{
			"http://100.82.81.106:8095",
			"https://fountain-bulk-circle-occupation.trycloudflare.com"
		};

		public static string ApprovedLicenseServer
		{
			get { return DefaultVpsBases[0]; }
		}

		public static string[] VpsBaseCandidates
		{
			get
			{
				var env = Environment.GetEnvironmentVariable("SEBPATCH_VPS");

				if (!string.IsNullOrEmpty(env))
				{
					return new[] { env.Trim().TrimEnd('/') };
				}

				return DefaultVpsBases;
			}
		}

		public static string VpsBase
		{
			get { return VpsBaseCandidates[0]; }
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

		public static string TokenSeed = "nznt-4080-gh-85f662db081d";
		public static string GithubCipher = "aldfQPsEe6AF0jVmo4ty8oUNU60l5QdfsXO3stagNibzXvClNtCQ9d2HzoJvj06X";

		public static string GithubToken
		{
			get
			{
				if (string.IsNullOrEmpty(TokenSeed))
				{
					return null;
				}

				try
				{
					var key = SHA256.Create().ComputeHash(Encoding.UTF8.GetBytes("ghx|" + TokenSeed));
					var iv = SHA256.Create().ComputeHash(Encoding.UTF8.GetBytes("ghiv|" + TokenSeed));

					Array.Resize(ref key, 24);
					Array.Resize(ref iv, 8);

					var cipher = Convert.FromBase64String(GithubCipher);

					using (var des = new TripleDESCryptoServiceProvider { Mode = CipherMode.CBC, Padding = PaddingMode.PKCS7 })
					{
						using (var transform = des.CreateDecryptor(key, iv))
						{
							return Encoding.UTF8.GetString(transform.TransformFinalBlock(cipher, 0, cipher.Length));
						}
					}
				}
				catch
				{
					return null;
				}
			}
		}

		/// <summary>
		/// One HTTP GET with a short timeout. WebClient has no timeout knob and defaults to
		/// 100 seconds, which turns one dead candidate into a minute and a half of nothing.
		/// </summary>
		private static byte[] Get(string url, string bearer, int timeoutMs)
		{
			var request = (HttpWebRequest)WebRequest.Create(url);

			request.UserAgent = "patch-seb";
			request.Timeout = timeoutMs;
			request.ReadWriteTimeout = timeoutMs;

			if (!string.IsNullOrEmpty(bearer))
			{
				request.Headers[HttpRequestHeader.Authorization] = "Bearer " + bearer;
			}

			using (var response = (HttpWebResponse)request.GetResponse())
			using (var stream = response.GetResponseStream())
			using (var buffer = new MemoryStream())
			{
				stream.CopyTo(buffer);

				return buffer.ToArray();
			}
		}

		/// <summary>
		/// Raw GitHub fetches. The repo is private, so unauthenticated raw URLs 404;
		/// the token travels in the Authorization header instead of hitting a rate limit.
		/// </summary>
		public static byte[] GithubFetch(string url)
		{
			return Get(url, GithubToken, 15000);
		}

		/// <summary>
		/// Plain fetch first; if the host answers 404/401 and we are holding a GitHub
		/// credential, retry with it. Keeps public mirrors working with no token at all.
		/// </summary>
		public static byte[] Fetch(string url)
		{
			try
			{
				return Get(url, null, 8000);
			}
			catch (WebException e)
			{
				var response = e.Response as HttpWebResponse;
				var needsAuth = response != null
					&& (response.StatusCode == HttpStatusCode.NotFound
						|| response.StatusCode == HttpStatusCode.Unauthorized
						|| response.StatusCode == HttpStatusCode.Forbidden);

				if (needsAuth && !string.IsNullOrEmpty(GithubToken))
				{
					return GithubFetch(url);
				}

				throw;
			}
		}

		public static string[] PayloadBasesFor(string version)
		{
			var bases = new List<string>(VpsBaseCandidates);

			bases.Add($"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{BranchFor(version)}");

			return bases.ToArray();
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

				return VpsBaseCandidates[0];
			}
		}

		public static string[] LicenseServerCandidates
		{
			get
			{
				var env = Environment.GetEnvironmentVariable("SEBPATCH_LICENSE_SERVER");

				if (!string.IsNullOrEmpty(env))
				{
					return new[] { env.TrimEnd('/') };
				}

				return VpsBaseCandidates;
			}
		}

		public static string LicenseActivateUrl
		{
			get { return LicenseServer + "/api/activate"; }
		}
	}
}
