using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZoneLauncher
{
    /// <summary>Keeps the launcher itself current: at start it compares its version with the latest
    /// release of the launcher repo and, if that is newer, swaps its own exe for the release's and
    /// restarts. A running exe can be renamed but not overwritten, so the old one becomes .old and
    /// is deleted at the next start.</summary>
    internal static class SelfUpdate
    {
        public const string Repo = "OxainZ/zone-coop-launcher";
        const string AssetName = "ZoneCoopLauncher.exe";

        static string ExePath => Assembly.GetExecutingAssembly().Location;
        public static Version Current => Assembly.GetExecutingAssembly().GetName().Version;

        /// <summary>Removes the exe a previous self-update left behind.</summary>
        public static void CleanupOld()
        {
            try { if (File.Exists(ExePath + ".old")) File.Delete(ExePath + ".old"); }
            catch (IOException) { }                 // the old process may still be closing
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>True if it installed a newer launcher and started it: the caller should then exit.</summary>
        public static async Task<bool> Run(IProgress<string> log)
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("ZoneCoopLauncher");
                string json = await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest");
                var root = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
                string tag = (string)root["tag_name"];
                if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) return false;
                if (Normalise(latest) <= Normalise(Current)) return false;

                var asset = ((object[])root["assets"]).Cast<Dictionary<string, object>>()
                    .FirstOrDefault(a => (string)a["name"] == AssetName);
                if (asset == null) return false;
                // GitHub records each asset's SHA-256; without it there is nothing to check the download against.
                string digest = asset.TryGetValue("digest", out var d) ? d as string : null;
                if (digest == null || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                {
                    log.Report($"Launcher {tag} is out, but its download has no checksum: get it from github.com/{Repo}/releases.");
                    return false;
                }

                log.Report($"Updating the launcher to {tag} ...");
                byte[] bytes = await http.GetByteArrayAsync((string)asset["browser_download_url"]);
                string actual;
                using (var sha = SHA256.Create())
                    actual = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                if (actual != digest.Substring(7).ToLowerInvariant())
                {
                    log.Report("The launcher update download is corrupted (checksum mismatch); keeping this version.");
                    return false;
                }

                string exe = ExePath, fresh = exe + ".new", old = exe + ".old";
                File.WriteAllBytes(fresh, bytes);
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Move(fresh, exe); }
                catch { File.Move(old, exe); throw; }   // put this version back rather than leave no launcher
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
                return true;
            }
        }

        // 0.3.1 and 0.3.1.0 are the same version.
        static Version Normalise(Version v) => new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
    }
}
