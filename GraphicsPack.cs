using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace ZoneLauncher
{
    /// <summary>Screen Space Shaders (by Ascii1457, ModDB). Not ours to redistribute and ModDB refuses
    /// automated downloads, so the player downloads the zip and the launcher installs it. A co-op update
    /// rewrites five shader files the pack replaces, so the pack is reinstalled after each update.</summary>
    internal static class GraphicsPack
    {
        public const string PageUrl = "https://www.moddb.com/mods/stalker-anomaly/addons/screen-space-shaders";
        const string ZipPattern = "ScreenSpaceShaders_Update23*.zip";

        // Install order matters: later modules overwrite earlier ones. Left out: the Enhanced Shaders
        // patches and 94 (need Enhanced Shaders), the ICE water variant, the vanilla-emission option,
        // mod-specific extras (Beefs NVGs, BaS, DAR) and the bundled exes (the co-op exe is SSS-ready).
        // Everyone in a session needs the same list: Interactive Grass adds a config file, and the
        // host refuses a player whose config files differ.
        static readonly string[] Modules =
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

        static string Manifest(GameInstall game) => Path.Combine(game.AppData, "zone_graphics_files.txt");
        public static bool IsInstalled(GameInstall game) => File.Exists(Manifest(game));

        /// <summary>The newest matching zip in the user's Downloads folder, or null.</summary>
        public static string FindZip()
        {
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (!Directory.Exists(downloads)) return null;
            return new DirectoryInfo(downloads).GetFiles(ZipPattern)
                .OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).FirstOrDefault();
        }

        public static void Install(GameInstall game, string zipPath, IProgress<string> log)
        {
            string root = Path.GetFullPath(game.Root).TrimEnd('\\') + "\\";
            var written = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                // Entries by module: "<module>/gamedata/..." or "<module>/db/...".
                var byModule = zip.Entries.Where(e => e.Name.Length > 0)
                    .Select(e => new { Entry = e, Parts = e.FullName.Replace('\\', '/').Split(new[] { '/' }, 2) })
                    .Where(x => x.Parts.Length == 2)
                    .GroupBy(x => x.Parts[0], StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
                foreach (string module in Modules)
                {
                    if (!byModule.TryGetValue(module, out var files))
                        throw new InvalidDataException($"The shader pack has no \"{module}\" folder: a different Screen Space Shaders version?");
                    foreach (var f in files)
                    {
                        string rel = f.Parts[1].Replace('/', '\\');
                        if (!rel.StartsWith("gamedata\\", StringComparison.OrdinalIgnoreCase) &&
                            !rel.StartsWith("db\\", StringComparison.OrdinalIgnoreCase)) continue;
                        string dest = Path.GetFullPath(Path.Combine(root, rel));
                        if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(dest));
                        f.Entry.ExtractToFile(dest, true);
                        written.Add(rel);
                    }
                    log.Report("Graphics: " + module);
                }
            }
            // Compiled shaders from before are stale.
            string cache = Path.Combine(game.AppData, "shaders_cache");
            if (Directory.Exists(cache)) Directory.Delete(cache, true);
            File.WriteAllLines(Manifest(game), written);
            log.Report($"Screen Space Shaders installed ({written.Count} files).");
        }
    }
}
