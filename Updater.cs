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
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("ZoneCoopLauncher/0.1");
            return c;
        }

        public static async Task<ReleaseInfo> GetLatest(string repo)
        {
            if (repo.StartsWith("REPLACE_", StringComparison.Ordinal))
                throw new InvalidOperationException("No release source is set yet (ReleaseRepo in settings.ini).");
            string json = await Http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest");
            var root = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(json);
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

            if (rel.ShaUrl != null)
            {
                string expected = (await Http.GetStringAsync(rel.ShaUrl)).Trim().Split(' ', '\t')[0].ToLowerInvariant();
                string actual;
                using (var sha = SHA256.Create())
                using (var f = File.OpenRead(zipPath))
                    actual = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                if (actual != expected) throw new InvalidOperationException("Download is corrupted (checksum mismatch). Try again.");
                log.Report("Checksum OK.");
            }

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

            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var e in zip.Entries)
                {
                    if (e.FullName.EndsWith("/")) continue;
                    string rel;
                    if (e.FullName.StartsWith("Anomaly/", StringComparison.OrdinalIgnoreCase)) rel = e.FullName.Substring(8);
                    else if (e.FullName.StartsWith("gamedata/", StringComparison.OrdinalIgnoreCase)) rel = e.FullName;
                    else continue;   // fomod\ and anything else is for mod managers

                    string dest = Path.GetFullPath(Path.Combine(root, rel.Replace('/', '\\')));
                    if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;   // no paths outside the game
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    e.ExtractToFile(dest, true);
                    written.Add(dest.Substring(root.Length));
                }
            }

            // Remove what the previous build installed and this one no longer carries
            // (a stale co-op script would still run).
            if (File.Exists(game.ManifestFile))
            {
                foreach (var old in File.ReadAllLines(game.ManifestFile))
                {
                    if (old.Length == 0 || written.Contains(old)) continue;
                    string path = Path.Combine(root, old);
                    if (File.Exists(path)) { File.Delete(path); log.Report("Removed old file " + old); }
                }
            }
            File.WriteAllLines(game.ManifestFile, written.OrderBy(x => x));
            log.Report($"{written.Count} files installed.");
        }

        // Once, before the first install: keep the stock exes so the game can be put back.
        static void BackupOriginals(GameInstall game, IProgress<string> log)
        {
            string backup = Path.Combine(game.Bin, "_stock_backup");
            if (Directory.Exists(backup)) return;
            Directory.CreateDirectory(backup);
            foreach (var f in Directory.GetFiles(game.Bin, "*.exe"))
                File.Copy(f, Path.Combine(backup, Path.GetFileName(f)));
            log.Report("Backed up the original game exes to bin\\_stock_backup.");
        }
    }
}
