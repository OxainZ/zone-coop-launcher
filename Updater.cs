using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZoneLauncher
{
    internal sealed class ReleaseInfo
    {
        public string Tag;
        public string ZipName;
        public string ZipUrl;
        public string ShaUrl;   // optional "<zip>.sha256" asset
    }

    /// <summary>Fetches the latest co-op build from GitHub Releases and installs it into a game folder.</summary>
    internal static class Updater
    {
        static readonly HttpClient Http = CreateClient();

        static HttpClient CreateClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("ZoneCoopLauncher");
            return c;
        }

        /// <summary>The newest release; with testBuilds, pre-releases count too (GitHub's "latest" never is one).</summary>
        public static async Task<ReleaseInfo> GetLatest(string repo, bool testBuilds = false)
        {
            if (repo.StartsWith("REPLACE_", StringComparison.Ordinal))
                throw new InvalidOperationException("No release source is set yet (ReleaseRepo in settings.ini).");
            var json = new JavaScriptSerializer();
            if (!testBuilds)
                return FromRelease((Dictionary<string, object>)json.DeserializeObject(
                    await Http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest")));
            // Newest first; drafts are not listed for anonymous callers, but skip them anyway.
            var list = ((object[])json.DeserializeObject(
                    await Http.GetStringAsync($"https://api.github.com/repos/{repo}/releases?per_page=20")))
                .Cast<Dictionary<string, object>>()
                .Where(r => !(r["draft"] is bool d && d));
            var newest = list.FirstOrDefault();
            if (newest == null) throw new InvalidOperationException("No releases found.");
            return FromRelease(newest);
        }

        static ReleaseInfo FromRelease(Dictionary<string, object> root)
        {
            var assets = ((object[])root["assets"]).Cast<Dictionary<string, object>>().ToList();
            var zip = assets.FirstOrDefault(a => ((string)a["name"]).EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            if (zip == null) throw new InvalidOperationException("The latest release has no .zip build attached.");
            string zipName = (string)zip["name"];
            var sha = assets.FirstOrDefault(a => (string)a["name"] == zipName + ".sha256");
            return new ReleaseInfo
            {
                Tag = (string)root["tag_name"],
                ZipName = zipName,
                ZipUrl = (string)zip["browser_download_url"],
                ShaUrl = sha != null ? (string)sha["browser_download_url"] : null,
            };
        }

        public static async Task Install(GameInstall game, ReleaseInfo rel, IProgress<string> log)
        {
            if (game.IsRunning())
                throw new InvalidOperationException("Anomaly is running. Close the game first, then install.");
            if (rel.ShaUrl == null)
                throw new InvalidOperationException($"Release {rel.Tag} has no checksum file; not installing it.");
            string tmp = Path.Combine(Path.GetTempPath(), "ZoneCoopLauncher");
            Directory.CreateDirectory(tmp);
            string zipPath = Path.Combine(tmp, rel.ZipName);

            log.Report($"Downloading {rel.ZipName} ({rel.Tag}) ...");
            using (var resp = await Http.GetAsync(rel.ZipUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                using (var src = await resp.Content.ReadAsStreamAsync())
                using (var dst = File.Create(zipPath))
                    await src.CopyToAsync(dst);
            }

            string expected = (await Http.GetStringAsync(rel.ShaUrl)).Trim().Split(' ', '\t')[0].ToLowerInvariant();
            string actual;
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(zipPath))
                actual = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
            if (actual != expected) throw new InvalidOperationException("Download is corrupted (checksum mismatch). Try again.");
            log.Report("Checksum OK.");

            // Until the new build is fully in place the folder holds a mix of builds: drop the
            // version mark so the launcher won't start the game on it.
            if (File.Exists(game.VersionFile)) File.Delete(game.VersionFile);
            await Task.Run(() => Extract(game, zipPath, log));
            File.WriteAllText(game.VersionFile, rel.Tag);
            File.Delete(zipPath);
            log.Report($"Installed co-op build {rel.Tag}.");
        }

        // The build zip holds Anomaly\ (bin + the engine's loose gamedata: merges into the game
        // folder) and gamedata\ (xrRazom's scripts and assets: into the game's gamedata).
        static void Extract(GameInstall game, string zipPath, IProgress<string> log)
        {
            string root = Path.GetFullPath(game.Root).TrimEnd('\\') + "\\";
            BackupOriginals(game, log);

            var previous = File.Exists(game.ManifestFile) ? File.ReadAllLines(game.ManifestFile) : new string[0];
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    foreach (var e in zip.Entries)
                    {
                        if (e.FullName.EndsWith("/")) continue;
                        string rel;
                        if (e.FullName.StartsWith("Anomaly/", StringComparison.OrdinalIgnoreCase)) rel = e.FullName.Substring(8);
                        else if (e.FullName.StartsWith("gamedata/", StringComparison.OrdinalIgnoreCase)) rel = e.FullName;
                        else continue;   // fomod\ and anything else is for mod managers

                        string dest = InsideGame(root, rel.Replace('/', '\\'));
                        if (dest == null) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        e.ExtractToFile(dest, true);
                        written.Add(dest.Substring(root.Length));
                    }
                }
            }
            catch
            {
                // Half-installed: remember both builds' files so the retry can still clean up.
                File.WriteAllLines(game.ManifestFile, previous.Where(l => l.Length > 0).Union(written, StringComparer.OrdinalIgnoreCase));
                throw;
            }

            // Remove what the previous build installed and this one no longer carries
            // (a stale co-op script would still run). The manifest is a plain file under
            // appdata, so only ever delete inside the game's bin and gamedata folders.
            foreach (var old in previous)
            {
                if (old.Length == 0 || written.Contains(old)) continue;
                string path = InsideGame(root, old);
                if (path == null) continue;
                string under = path.Substring(root.Length);
                if (!under.StartsWith("bin\\", StringComparison.OrdinalIgnoreCase) &&
                    !under.StartsWith("gamedata\\", StringComparison.OrdinalIgnoreCase)) continue;
                if (File.Exists(path)) { File.Delete(path); log.Report("Removed old file " + old); }
            }
            File.WriteAllLines(game.ManifestFile, written.OrderBy(x => x));
            log.Report($"{written.Count} files installed.");
        }

        // The full path of a relative path in the game folder, or null if it would land outside it.
        static string InsideGame(string root, string rel)
        {
            if (rel.Length == 0 || Path.IsPathRooted(rel) || rel.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            string full = Path.GetFullPath(Path.Combine(root, rel));
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full.Length > root.Length ? full : null;
        }

        // Once, before the first install: keep the stock exes so the game can be put back.
        // Copied into a temporary folder first, so a failed copy is retried next time.
        static void BackupOriginals(GameInstall game, IProgress<string> log)
        {
            string backup = Path.Combine(game.Bin, "_stock_backup");
            if (Directory.Exists(backup)) return;
            string tmp = backup + ".partial";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            foreach (var f in Directory.GetFiles(game.Bin, "*.exe"))
                File.Copy(f, Path.Combine(tmp, Path.GetFileName(f)));
            Directory.Move(tmp, backup);
            log.Report("Backed up the original game exes to bin\\_stock_backup.");
        }
    }
}
