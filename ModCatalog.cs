using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ZoneLauncher
{
    /// <summary>One third-party mod the launcher can install from the player's own download. These mods
    /// are not ours to redistribute and ModDB refuses automated downloads, so the player downloads each
    /// file and the launcher does the rest.</summary>
    internal sealed class ModInfo
    {
        public string Id, Name, Page, FilePattern, Hint;
        public bool ChangesGameplay;   // changes config files: everyone in a session needs it
        // Set for mods their author publishes on GitHub: the launcher fetches the archive itself (pinned to
        // a commit, so the content never changes under us) and installs it for everyone, no clicks.
        public string ArchiveUrl;
        public bool Auto => ArchiveUrl != null;
    }

    internal static class ModCatalog
    {
        // Install order is this list's order: later mods overwrite earlier ones.
        public static readonly ModInfo[] All =
        {
            // Anomaly Mod Configuration Menu (RAX-Anomaly): the in-game settings menu other mods use,
            // Screen Space Shaders included. Without it SSS runs on its script defaults (motion blur and
            // weapon edge blur on) and cannot be set in game.
            new ModInfo { Id = "mcm", Name = "Mod Configuration Menu", ChangesGameplay = true,
                Page = "https://github.com/RAX-Anomaly/Anomaly-Mod-Configuration-Menu",
                ArchiveUrl = "https://github.com/RAX-Anomaly/Anomaly-Mod-Configuration-Menu/archive/" + McmCommit + ".zip",
                Hint = "1.7.2, from GitHub" },
            new ModInfo { Id = "bas", Name = "Boomsticks and Sharpsticks", ChangesGameplay = true,
                Page = "https://www.moddb.com/search?q=Boomsticks+and+Sharpsticks",
                FilePattern = "Boomsticks_and_Sharpsticks_*.7z", Hint = "the main file, 02-Oct-2022" },
            new ModInfo { Id = "es", Name = "Enhanced Shaders and Color Grading",
                Page = "https://www.moddb.com/addons/enhanced-shaders-and-color-grading-for-151",
                FilePattern = "Enhanced_Shaders_Color_Grading_1.10*.zip", Hint = "version 1.10" },
            new ModInfo { Id = "sss", Name = "Screen Space Shaders", ChangesGameplay = true,
                Page = "https://www.moddb.com/mods/stalker-anomaly/addons/screen-space-shaders",
                FilePattern = "ScreenSpaceShaders_Update23*.zip", Hint = "Update 23.5, for Anomaly 1.5.3" },
        };

        // Screen Space Shaders modules, in order. Left out: the ICE water variant, the vanilla-emission
        // option, extras for mods we do not install (Beefs NVGs, DAR) and the bundled exes (the co-op exe
        // is SSS-ready). Interactive Grass adds a config file, so everyone needs the same set.
        static readonly string[] SssModules =
        {
            "00 - MAIN FILE", "00 - MAIN FILE (MV)",
            "01 - AO", "02 - SSS", "03 - SSR", "04 - SSR Water",
            "05 - Rain", "05 - Rain - Footsteps", "05 - Rain - HUD Raindrops", "05 - Rain - Puddles",
            "06 - Weapons DOF", "07 - Indirect Light", "08 - New Shadow & Light Features",
            "09 - Interactive Grass", "10 - Wind", "11 - Terrain Upgrade",
            "50 - PostProcess - LUT", "51 - PostProcess - BLOOM", "52 - PostProcess - Motion Blur", "53 - PostProcess - TAA",
            "90 - SKY DEBANDING", "91 - FLORA FIXES & IMPROVEMENTS", "92 - FOG", "93 - BLOOD DECALS",
            "95 - PARALLAX", "96 - GLASS", "992 - ( EXTRA ) Detectors+ [ Vanilla ]",
        };

        /// <summary>The folders, in order, that a mod copies from its archive, given what else is installed.</summary>
        static IEnumerable<string> Steps(string id, ISet<string> chosen)
        {
            switch (id)
            {
                case "mcm": return new[] { "Anomaly-Mod-Configuration-Menu-" + McmCommit };
                case "bas": return new[] { "001. Boomsticks and Sharpsticks 02-Oct-2022" };
                case "es": return new[] { "01 Enhanced Shaders - PBR", "02 Enhanced Color Grading" };
                case "sss":
                    var list = SssModules.ToList();
                    if (chosen.Contains("es"))
                    {
                        list.Insert(list.IndexOf("95 - PARALLAX"), "94 - IMPROVED GLOSS & WET SURFACES - [ ES Required ]");
                        list.Add("00 - PATCH - [ Enhanced Shaders 1.10 ]");
                    }
                    if (chosen.Contains("bas")) list.Add("991 - ( EXTRA ) Laser+ [ BAS ]");
                    return list;
            }
            throw new ArgumentException(id);
        }

        const string McmCommit = "0e0484ba9636336abee8e89a79c2daece5249689";   // MCM 1.7.2

        static string Cache => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZoneCoopLauncher", "mods");

        /// <summary>The archive of an automatic mod, downloaded once into the launcher's cache.</summary>
        static async Task<string> Fetch(ModInfo mod, IProgress<string> log)
        {
            string file = Path.Combine(Cache, mod.Id + "-" + Path.GetFileName(new Uri(mod.ArchiveUrl).AbsolutePath));
            if (File.Exists(file)) return file;
            Directory.CreateDirectory(Cache);
            log.Report($"{mod.Name}: downloading ...");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("ZoneCoopLauncher");
                byte[] bytes = await http.GetByteArrayAsync(mod.ArchiveUrl);
                File.WriteAllBytes(file + ".part", bytes);
            }
            File.Move(file + ".part", file);
            return file;
        }

        /// <summary>True when an automatic mod is not installed in this game yet.</summary>
        public static bool AutoModsMissing(GameInstall game)
        {
            var have = Installed(game);
            return All.Any(m => m.Auto && !have.Contains(m.Id));
        }

        static readonly string[] CopiedFolders = { "gamedata", "db", "appdata" };

        static string ListFile(GameInstall game) => Path.Combine(game.AppData, "zone_mods.txt");
        static string FilesFile(GameInstall game) => Path.Combine(game.AppData, "zone_mods_files.txt");

        /// <summary>The mods installed in this game. A graphics-pack install from launcher 0.2.3 counts as "sss".</summary>
        public static HashSet<string> Installed(GameInstall game)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(ListFile(game))) set.UnionWith(File.ReadAllLines(ListFile(game)).Where(l => l.Length > 0));
            if (File.Exists(Path.Combine(game.AppData, "zone_graphics_files.txt"))) set.Add("sss");
            return set;
        }

        public static string Downloads => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        [DllImport("shell32.dll")]
        static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        // The real Downloads folder: OneDrive or the player may have moved it off %USERPROFILE%.
        static string KnownDownloads()
        {
            if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out IntPtr p) != 0) return null;
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }

        // Folders the player pointed at with "Find files...".
        static string ExtraDirsFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZoneCoopLauncher", "download_dirs.txt");

        public static void AddSearchDir(string dir)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ExtraDirsFile));
            File.AppendAllLines(ExtraDirsFile, new[] { dir });
        }

        // A browser's own "save downloads to" folder, when it is set to one.
        static IEnumerable<string> BrowserDirs()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var prefs in new[] { @"Microsoft\Edge\User Data\Default\Preferences", @"Google\Chrome\User Data\Default\Preferences",
                                          @"BraveSoftware\Brave-Browser\User Data\Default\Preferences" })
            {
                string f = Path.Combine(local, prefs), text;
                try { text = File.Exists(f) ? File.ReadAllText(f) : null; } catch (IOException) { continue; }
                if (text == null) continue;
                foreach (Match m in Regex.Matches(text, "\"default_directory\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\""))
                    yield return Regex.Unescape(m.Groups[1].Value);
            }
            string ff = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(ff))
                foreach (var js in Directory.GetFiles(ff, "prefs.js", SearchOption.AllDirectories))
                {
                    Match m = Regex.Match(File.ReadAllText(js), "user_pref\\(\"browser\\.download\\.dir\", \"((?:[^\"\\\\]|\\\\.)*)\"\\);");
                    if (m.Success) yield return Regex.Unescape(m.Groups[1].Value);
                }
        }

        /// <summary>Every folder a downloaded mod may be in.</summary>
        public static List<string> SearchDirs()
        {
            var dirs = new List<string> { KnownDownloads(), Downloads,
                Path.Combine(Environment.GetEnvironmentVariable("OneDrive") ?? "", "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) };
            try { dirs.AddRange(BrowserDirs()); } catch (Exception) { }
            if (File.Exists(ExtraDirsFile)) dirs.AddRange(File.ReadAllLines(ExtraDirsFile));
            dirs.Add(RescueDir);
            return dirs.Where(d => !string.IsNullOrWhiteSpace(d) && Path.IsPathRooted(d) && Directory.Exists(d))
                       .Select(d => Path.GetFullPath(d).TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The newest matching file in any download folder, or null.</summary>
        public static string FindDownload(ModInfo mod) => FindDownload(mod, SearchDirs());

        public static string FindDownload(ModInfo mod, List<string> dirs)
        {
            if (mod.Auto) return null;
            return dirs.SelectMany(d => new DirectoryInfo(d).GetFiles(mod.FilePattern))
                .OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).FirstOrDefault();
        }

        // Browsers (Edge most of all) can sit at 100 % on a big ModDB file and never rename it from
        // "Unconfirmed 123.crdownload"; closing the browser then deletes it. A finished-but-stuck file is
        // a complete archive: recognised by its contents and copied out under the mod's own name.
        static string RescueDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZoneCoopLauncher", "rescued");
        static readonly Dictionary<string, string> RescueName = new Dictionary<string, string>
        {
            ["bas"] = "Boomsticks_and_Sharpsticks_02-Oct-2022.7z",
            ["es"] = "Enhanced_Shaders_Color_Grading_1.10.zip",
            ["sss"] = "ScreenSpaceShaders_Update23_5.zip",
        };
        static readonly HashSet<string> rescueChecked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Copies out any stalled browser download that is a complete mod archive. Returns what it rescued.</summary>
        public static async Task<List<string>> RescueStalledDownloads()
        {
            var rescued = new List<string>();
            foreach (string dir in SearchDirs())
                foreach (var f in new DirectoryInfo(dir).GetFiles("*.crdownload").Concat(new DirectoryInfo(dir).GetFiles("*.part")))
                {
                    // Still growing, or too small to be one of these mods: look again later.
                    if (f.Length < 50L * 1024 * 1024 || DateTime.UtcNow - f.LastWriteTimeUtc < TimeSpan.FromSeconds(20)) continue;
                    string key = f.FullName + "|" + f.Length;
                    if (!rescueChecked.Add(key)) continue;
                    string listing = await ListArchive(f.FullName);
                    if (listing == null) continue;   // incomplete or not an archive
                    var mod = All.FirstOrDefault(m => RescueName.ContainsKey(m.Id) &&
                        listing.IndexOf(Steps(m.Id, new HashSet<string>()).First(), StringComparison.OrdinalIgnoreCase) >= 0);
                    if (mod == null) continue;
                    Directory.CreateDirectory(RescueDir);
                    string dest = Path.Combine(RescueDir, RescueName[mod.Id]);
                    await Task.Run(() =>
                    {
                        using (var src = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var dst = File.Create(dest + ".tmp")) src.CopyTo(dst);
                        if (File.Exists(dest)) File.Delete(dest);
                        File.Move(dest + ".tmp", dest);
                    });
                    rescued.Add(mod.Name);
                }
            return rescued;
        }

        // The archive's file list, or null when it is not a whole zip / 7z (both keep their index at the end).
        static async Task<string> ListArchive(string path)
        {
            var head = new byte[2];
            using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                if (s.Read(head, 0, 2) < 2) return null;
            if (head[0] == 'P' && head[1] == 'K')
                return await Task.Run(() =>
                {
                    try
                    {
                        using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var z = new ZipArchive(s, ZipArchiveMode.Read))
                            return string.Join("\n", z.Entries.Select(e => e.FullName.Replace('/', '\\')));
                    }
                    catch (InvalidDataException) { return null; }
                });
            if (head[0] != '7' || head[1] != 'z') return null;
            var psi = new ProcessStartInfo(await SevenZip(), $"l \"{path}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                var output = p.StandardOutput.ReadToEndAsync();
                var errors = p.StandardError.ReadToEndAsync();
                await Task.Run(() => p.WaitForExit());
                return p.ExitCode == 0 ? await output : null;
            }
        }

        /// <summary>The mod a file is the download of, or null.</summary>
        public static ModInfo ModForFile(string path) =>
            All.FirstOrDefault(m => !m.Auto && new DirectoryInfo(Path.GetDirectoryName(path)).GetFiles(m.FilePattern)
                .Any(f => string.Equals(f.FullName, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)));

        /// <summary>Installs the given mods (and keeps every already installed one), in catalog order.</summary>
        public static async Task Install(GameInstall game, ISet<string> wanted, IProgress<string> log)
        {
            var previous = Installed(game);
            var chosen = new HashSet<string>(previous, StringComparer.OrdinalIgnoreCase);
            chosen.UnionWith(wanted);
            chosen.UnionWith(All.Where(m => m.Auto).Select(m => m.Id));   // everyone gets these
            string root = Path.GetFullPath(game.Root).TrimEnd('\\') + "\\";
            var written = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var done = new List<string>();
            // Removed only when every mod went in: a half-copied set mixes shader versions.
            Directory.CreateDirectory(game.AppData);
            File.WriteAllText(IncompleteFile(game), "1");
            foreach (var mod in All.Where(m => chosen.Contains(m.Id)))
            {
                string archive = mod.Auto ? await Fetch(mod, log) : FindDownload(mod);
                if (archive == null) { log.Report($"{mod.Name}: its download is not in Downloads, skipped."); continue; }
                string tmp = Path.Combine(Path.GetTempPath(), "zone_mod_" + Guid.NewGuid().ToString("N"));
                try
                {
                    log.Report($"{mod.Name}: unpacking {Path.GetFileName(archive)} ...");
                    await Unpack(archive, tmp);
                    foreach (string step in Steps(mod.Id, chosen))
                    {
                        string src = Path.Combine(tmp, step);
                        if (!Directory.Exists(src))
                            throw new InvalidDataException($"{mod.Name}: the download has no \"{step}\" folder. Is it the right version ({mod.Hint})?");
                        foreach (string top in CopiedFolders)
                        {
                            string from = Path.Combine(src, top);
                            if (!Directory.Exists(from)) continue;
                            foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                            {
                                string rel = top + file.Substring(from.Length);
                                string dest = Path.GetFullPath(Path.Combine(root, rel));
                                if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                                File.Copy(file, dest, true);
                                written.Add(rel);
                            }
                        }
                    }
                    done.Add(mod.Id);
                    log.Report($"{mod.Name}: installed.");
                }
                finally { try { Directory.Delete(tmp, true); } catch (IOException) { } }
            }
            // Compiled shaders from before are stale.
            string cache = Path.Combine(game.AppData, "shaders_cache");
            if (Directory.Exists(cache)) Directory.Delete(cache, true);
            // A mod whose download has gone keeps its files, so it stays listed.
            File.WriteAllLines(ListFile(game), All.Where(m => done.Contains(m.Id) || previous.Contains(m.Id)).Select(m => m.Id));
            var files = File.Exists(FilesFile(game)) ? new SortedSet<string>(File.ReadAllLines(FilesFile(game)), StringComparer.OrdinalIgnoreCase) : new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            files.UnionWith(written);
            File.WriteAllLines(FilesFile(game), files);
            File.Delete(IncompleteFile(game));
        }

        static string IncompleteFile(GameInstall game) => Path.Combine(game.AppData, "zone_mods_incomplete.txt");

        /// <summary>True when the last mod install stopped part way.</summary>
        public static bool InstallIncomplete(GameInstall game) => File.Exists(IncompleteFile(game));

        static async Task Unpack(string archive, string dest)
        {
            Directory.CreateDirectory(dest);
            if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                await Task.Run(() => ZipFile.ExtractToDirectory(archive, dest));
                return;
            }
            string sevenZip = await SevenZip();
            var psi = new ProcessStartInfo(sevenZip, $"x \"{archive}\" -o\"{dest}\" -y")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                var output = p.StandardOutput.ReadToEndAsync();
                var errors = p.StandardError.ReadToEndAsync();
                await Task.Run(() => p.WaitForExit());
                if (p.ExitCode != 0) throw new IOException($"Could not unpack {Path.GetFileName(archive)}: {(await errors).Trim()}");
            }
        }

        // 7-Zip's own standalone .7z extractor (LGPL), fetched once from 7-zip.org.
        const string SevenZrUrl = "https://www.7-zip.org/a/7zr.exe";

        static async Task<string> SevenZip()
        {
            string installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe");
            if (File.Exists(installed)) return installed;
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZoneCoopLauncher");
            string exe = Path.Combine(dir, "7zr.exe");
            if (File.Exists(exe)) return exe;
            Directory.CreateDirectory(dir);
            using (var http = new HttpClient())
            {
                byte[] bytes = await http.GetByteArrayAsync(SevenZrUrl);
                File.WriteAllBytes(exe + ".part", bytes);
            }
            File.Move(exe + ".part", exe);
            return exe;
        }
    }
}
