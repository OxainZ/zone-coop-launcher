using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace ZoneLauncher
{
    /// <summary>The Fireside ReShade look (BloomingHDR + AMD CAS), for players who installed ReShade
    /// themselves. ReShade and the effects are not ours to ship: the effect files come straight from
    /// their authors' GitHub repositories, pinned to the commits we tested, onto the player's own PC.
    /// Applied once per game folder, so a player's own tuning afterwards is kept.</summary>
    internal static class ReShadeLook
    {
        public const string Version = "2";
        public const string PresetName = "ZoneCoopLook.ini";

        // (url, file name) - all go into bin\reshade-shaders\Shaders.
        static readonly string[][] Files =
        {
            new[] { "https://raw.githubusercontent.com/BlueSkyDefender/AstrayFX/59bae8b33e34f37a8e521e666864085ccbf08535/Shaders/BloomingHDR.fx", "BloomingHDR.fx" },
            new[] { "https://raw.githubusercontent.com/CeeJayDK/SweetFX/93ddf39b357f5da534ed6d34ba4ec8cc7dcfa361/Shaders/SweetFX/CAS.fx", "CAS.fx" },
            new[] { "https://raw.githubusercontent.com/crosire/reshade-shaders/fd0022170615ce0d8162d219bff07232fa6dd84f/Shaders/ReShade.fxh", "ReShade.fxh" },
            new[] { "https://raw.githubusercontent.com/crosire/reshade-shaders/fd0022170615ce0d8162d219bff07232fa6dd84f/Shaders/ReShadeUI.fxh", "ReShadeUI.fxh" },
        };

        // Tuned for Anomaly + Enhanced Shaders + Screen Space Shaders: BloomingHDR near neutral (ES already
        // tonemaps, SSS already blooms), CAS last to undo TAA softness without halos.
        // v2: stronger CAS (0.8, contrast 0.3) for the crisp foliage and concrete of the overcast look.
        const string Preset =
@"Techniques=Blooming_HDR@BloomingHDR.fx,ContrastAdaptiveSharpen@CAS.fx
TechniqueSorting=Blooming_HDR@BloomingHDR.fx,ContrastAdaptiveSharpen@CAS.fx

[BloomingHDR.fx]
Adapt_Adjust=0.500000
Adapt_Seek=0.500000
Auto_Bloom=0
Auto_Exposure=0
BloomCurve=2.000000
BloomSensitivity=1.000000
Bloom_BA_iToneMapper=0
Bloom_Intensity=0.030000,0.300000
Bloom_Spread=1.000000
CBT_Adjust=0.600000
Contrast=0.800000
Debug_View=0
Dither_Bloom=0.125000
Exp=0.250000
Gamma=2.200000
GreyValue=0.128000
HDR_BP=0.500000
Inv_Tonemappers=2
Saturate=1.000000
Saturation=0.250000,0.250000
Tonemappers=0
WP=1.000000

[CAS.fx]
Contrast=0.300000
Sharpening=0.800000
";

        static string Marker(GameInstall game) => Path.Combine(game.AppData, "zone_reshade_look.txt");

        /// <summary>True when the game folder has ReShade's DirectX proxy dll.</summary>
        public static bool ReShadeInstalled(GameInstall game)
        {
            foreach (string dll in new[] { "dxgi.dll", "d3d11.dll" })
            {
                string path = Path.Combine(game.Bin, dll);
                if (!File.Exists(path)) continue;
                var info = FileVersionInfo.GetVersionInfo(path);
                if ((info.ProductName ?? "").IndexOf("ReShade", StringComparison.OrdinalIgnoreCase) >= 0
                    || (info.FileDescription ?? "").IndexOf("ReShade", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        public static bool Applied(GameInstall game) =>
            File.Exists(Marker(game)) && File.ReadAllText(Marker(game)).Trim() == Version;

        /// <summary>Downloads the effects and makes our preset ReShade's active one, once.</summary>
        public static async Task Apply(GameInstall game, IProgress<string> log)
        {
            if (!ReShadeInstalled(game) || Applied(game)) return;
            log.Report("ReShade found: adding the Fireside look (BloomingHDR + sharpening) ...");
            string shaders = Path.Combine(game.Bin, "reshade-shaders", "Shaders");
            Directory.CreateDirectory(shaders);
            Directory.CreateDirectory(Path.Combine(game.Bin, "reshade-shaders", "Textures"));
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
            {
                foreach (var f in Files)
                {
                    byte[] bytes = await http.GetByteArrayAsync(f[0]);
                    string dest = Path.Combine(shaders, f[1]);
                    File.WriteAllBytes(dest + ".part", bytes);
                    if (File.Exists(dest)) File.Delete(dest);
                    File.Move(dest + ".part", dest);
                }
            }
            File.WriteAllText(Path.Combine(game.Bin, PresetName), Preset.Replace("\r\n", "\n").Replace("\n", "\r\n"));

            string ini = Path.Combine(game.Bin, "ReShade.ini");
            var lines = File.Exists(ini) ? File.ReadAllLines(ini).ToList() : new List<string>();
            SetValue(lines, "GENERAL", "EffectSearchPaths", @".\reshade-shaders\Shaders\**");
            SetValue(lines, "GENERAL", "TextureSearchPaths", @".\reshade-shaders\Textures\**");
            SetValue(lines, "GENERAL", "PresetPath", @".\" + PresetName);
            File.WriteAllLines(ini, lines);

            File.WriteAllText(Marker(game), Version);
            log.Report("Fireside look added. In game, Home opens ReShade to tune or switch it off.");
        }

        /// <summary>Sets key=value in [section] of an ini held as lines, adding the section or key if missing.</summary>
        static void SetValue(List<string> lines, string section, string key, string value)
        {
            int start = lines.FindIndex(l => l.Trim().Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase));
            if (start < 0)
            {
                lines.Insert(0, "[" + section + "]");
                lines.Insert(1, key + "=" + value);
                lines.Insert(2, "");
                return;
            }
            int end = lines.FindIndex(start + 1, l => l.TrimStart().StartsWith("["));
            if (end < 0) end = lines.Count;
            for (int i = start + 1; i < end; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq > 0 && lines[i].Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = key + "=" + value;
                    return;
                }
            }
            lines.Insert(start + 1, key + "=" + value);
        }
    }
}
