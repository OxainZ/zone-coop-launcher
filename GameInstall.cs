using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ZoneLauncher
{
    /// <summary>One Anomaly 1.5.3 install folder: validation, player name, launching.</summary>
    internal sealed class GameInstall
    {
        public const string ExeName = "AnomalyDX11AVX.exe";
        public const int DefaultPort = 27015;

        public readonly string Root;
        public GameInstall(string root) { Root = root; }

        public string Bin => Path.Combine(Root, "bin");
        public string AppData => Path.Combine(Root, "appdata");
        public string Exe => Path.Combine(Bin, ExeName);
        public string VersionFile => Path.Combine(AppData, "zone_coop_version.txt");
        public string ManifestFile => Path.Combine(AppData, "zone_coop_files.txt");

        /// <summary>Null when the folder is an Anomaly install, else what is wrong with it.</summary>
        public string Problem()
        {
            if (string.IsNullOrWhiteSpace(Root) || Root.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Directory.Exists(Root))
                return "Pick your Anomaly 1.5.3 folder.";
            if (!File.Exists(Path.Combine(Root, "fsgame.ltx")) || !Directory.Exists(Path.Combine(Root, "db")))
                return "That folder is not an Anomaly install (no fsgame.ltx / db folder).";
            if (!File.Exists(Path.Combine(Root, "changes152to153.txt")))
                return "This looks like an older Anomaly. Co-op needs Anomaly 1.5.3.";
            string lower = Root.ToLowerInvariant();
            if (lower.Contains(@"\program files") || lower.Contains(@"\onedrive"))
                return "Move Anomaly out of Program Files / OneDrive (for example to C:\\Games\\Anomaly).";
            return null;
        }

        public string InstalledVersion() => File.Exists(VersionFile) ? File.ReadAllText(VersionFile).Trim() : "";
        public bool CoopInstalled => File.Exists(Exe) && InstalledVersion().Length > 0;

        // The co-op exe and GameNetworkingSockets.dll are built with MSVC 14.52 (VS 2026); the
        // installed Visual C++ runtime must be at least that new, or the game can fail to start
        // or crash in the networking code. Anomaly's own requirement ("2015-2022") is older.
        public const int MinVcRuntimeMinor = 52;
        public const string VcRuntimeUrl = "https://aka.ms/vc14/vc_redist.x64.exe";

        public static bool VcRuntimeOk()
        {
            using (var key = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                .OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\X64"))
            {
                if (key == null || !(key.GetValue("Installed") is int installed) || installed != 1) return false;
                return key.GetValue("Major") is int major && key.GetValue("Minor") is int minor
                    && (major > 14 || (major == 14 && minor >= MinVcRuntimeMinor));
            }
        }

        public bool IsRunning() => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)).Length > 0;

        // A server-list id is the host's decimal player id and nothing else: it goes on the command line.
        public static bool IsPlayerId(string id) => id != null && Regex.IsMatch(id, "^[1-9][0-9]{0,19}$");

        // Letters, digits, '_' and '-' only: the host rejects a name it would have to change.
        public static string CleanName(string name)
        {
            string s = Regex.Replace(name ?? "", @"[^A-Za-z0-9_\-]", "_").Trim('_');
            return s.Length > 24 ? s.Substring(0, 24) : s;
        }

        /// <summary>Writes co-op settings into appdata\user.ltx, the game's own settings file:
        /// the player name, whether a loaded game opens a session, and whether that session is an online
        /// (server-list, no ports needed) one or a direct-IP one on port 27015.</summary>
        public void WriteCoopSettings(string name, bool host, bool online, bool aiNpcs = false)
        {
            Directory.CreateDirectory(AppData);
            string path = Path.Combine(AppData, "user.ltx");
            var values = new System.Collections.Generic.Dictionary<string, string>
            {
                ["xrr_player_name"] = name,
                ["xrr_host_session"] = host ? "on" : "off",
                ["xrr_host_steam"] = online ? "on" : "off",   // in this build "steam" = the lobby's P2P session
                // On at engine default, and with Anomaly's terrain shaders it can stop the ground
                // from drawing (flat grey, seen on an RX 9070 XT).
                ["r4_enable_tessellation"] = "off",
                // The launcher starts the DX11 exe. Without this line (a fresh install that never ran
                // AnomalyLauncher) the engine keeps r2_sun_static on, and Enhanced Shaders + Screen Space
                // Shaders fail to compile combine_1 under USE_R2_STATIC_SUN.
                ["renderer"] = "renderer_r4",
                // Only the host talks to the model; a joining game must never run it.
                ["xrr_ai_npc"] = host && aiNpcs ? "on" : "off",
            };
            // Once per look version and game folder, so players can change them afterwards.
            // v1: full-resolution textures (Anomaly's default drops the top two mip levels), 16x anisotropic.
            // v2: the overcast "dead Zone" look: colder, less saturated colour (Enhanced Shaders grading,
            // 0.5 is neutral and lower crushes that channel, so red slightly down, blue slightly up), grass
            // denser and farther out (lower density value = more grass), the farthest tree/object LOD and
            // grass shadows.
            bool firstLook = !File.Exists(LookMarker) || File.ReadAllText(LookMarker).Trim() != LookVersion;
            if (firstLook)
            {
                values["r__color_grading"] = "(0.470000, 0.500000, 0.540000)";
                values["r__saturation"] = "0.8";
                values["texture_lod"] = "0";
                values["r__tf_aniso"] = "16";
                values["r__detail_radius"] = "150";
                values["r__detail_density"] = "0.4";
                values["r__geometry_lod"] = "1.5";
                values["r__enable_grass_shadow"] = "on";
            }
            // user.ltx is in the system ANSI code page; read and write it the same way.
            var lines = File.Exists(path) ? File.ReadAllLines(path, Encoding.Default).ToList() : new System.Collections.Generic.List<string>();
            lines.RemoveAll(l => values.Keys.Any(k => l.StartsWith(k + " ", StringComparison.Ordinal)));
            lines.AddRange(values.Select(kv => kv.Key + " " + kv.Value));
            File.WriteAllLines(path, lines, Encoding.Default);
            if (firstLook) File.WriteAllText(LookMarker, LookVersion);
        }

        const string LookVersion = "2";

        public string LookMarker => Path.Combine(AppData, "zone_look_settings.txt");

        /// <summary>"1.2.3.4" or "1.2.3.4:port" → normalised "IP:port", or null.</summary>
        public static string NormaliseAddress(string text)
        {
            text = (text ?? "").Trim();
            string host = text, portText = null;
            int colon = text.LastIndexOf(':');
            if (colon > 0) { host = text.Substring(0, colon); portText = text.Substring(colon + 1); }
            if (!IPAddress.TryParse(host, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return null;
            int port = DefaultPort;
            if (portText != null && (!int.TryParse(portText, out port) || port < 1 || port > 65535)) return null;
            return ip + ":" + port;
        }

        /// <summary>Starts the game; joinTarget is a host's player id from the server list, or an IP:port.</summary>
        public Process Launch(string joinTarget, string lobbyUrl, bool relayOnly)
        {
            ArchiveLastLog();
            string args = "-xrr_lobby " + Lobby.GameUrl(lobbyUrl);
            if (joinTarget != null) args += " -xrr_join " + joinTarget;
            // Online (lobby) connections offer only the TURN relay address, so the other side never learns our IP.
            if (relayOnly) args += " -xrr_relay_only";
            return Process.Start(new ProcessStartInfo(Exe, args) { WorkingDirectory = Bin, UseShellExecute = false });
        }

        public const int KeptSessionLogs = 30;
        public string SessionLogs => Path.Combine(AppData, "logs", "sessions");

        /// <summary>The game empties its log at every start; keep the last session's in logs\sessions,
        /// named by when it ended, and the newest <see cref="KeptSessionLogs"/> of them.</summary>
        public void ArchiveLastLog()
        {
            try
            {
                var logs = new DirectoryInfo(Path.Combine(AppData, "logs"));
                if (!logs.Exists) return;
                Directory.CreateDirectory(SessionLogs);
                foreach (var log in logs.GetFiles("xray_*.log"))
                {
                    string dest = Path.Combine(SessionLogs, log.LastWriteTime.ToString("yyyy-MM-dd_HH-mm-ss") + ".log");
                    if (log.Length > 0 && !File.Exists(dest)) log.CopyTo(dest);
                }
                foreach (var old in new DirectoryInfo(SessionLogs).GetFiles("*.log")
                             .OrderByDescending(f => f.Name).Skip(KeptSessionLogs))
                    old.Delete();
            }
            catch (IOException) { }               // a log kept open elsewhere must not stop the game starting
            catch (UnauthorizedAccessException) { }
        }

        // What the engine writes when it stops on an error: a fatal assert or crash, or a shader that
        // does not compile (the dialog the player sees says only "check your log file").
        static readonly string[] CrashMarkers = { "FATAL ERROR", "stack trace:", ": error X" };

        /// <summary>The game's log when its last run ended on an error, else null.</summary>
        public string CrashedLog()
        {
            var logs = new DirectoryInfo(Path.Combine(AppData, "logs"));
            if (!logs.Exists) return null;
            var log = logs.GetFiles("xray_*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (log == null || log.Length == 0) return null;
            string text;
            using (var s = new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var r = new StreamReader(s, Encoding.Default)) text = r.ReadToEnd();
            return CrashMarkers.Any(m => text.IndexOf(m, StringComparison.Ordinal) >= 0) ? log.FullName : null;
        }

        /// <summary>Zips the crashed log, and any crash dump written since the run started, onto the Desktop.</summary>
        public string SaveCrashReport(string log)
        {
            string zip = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                $"Fireside crash report {DateTime.Now:yyyy-MM-dd HH-mm}.zip");
            if (File.Exists(zip)) File.Delete(zip);
            using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, log, Path.GetFileName(log));
                DateTime started = File.GetCreationTimeUtc(log);
                foreach (var dump in new DirectoryInfo(Path.GetDirectoryName(log)).GetFiles("*.mdmp")
                             .Where(d => d.LastWriteTimeUtc >= started && d.Length < 64L * 1024 * 1024))
                    System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, dump.FullName, dump.Name);
                foreach (var name in new[] { VersionFile, Path.Combine(AppData, "zone_mods.txt") })
                    if (File.Exists(name)) System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(z, name, Path.GetFileName(name));
            }
            return zip;
        }
    }
}
