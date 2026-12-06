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
            if (string.IsNullOrWhiteSpace(Root) || !Directory.Exists(Root)) return "Pick your Anomaly 1.5.3 folder.";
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

        // Letters, digits, '_' and '-' only: the host rejects a name it would have to change.
        public static string CleanName(string name)
        {
            string s = Regex.Replace(name ?? "", @"[^A-Za-z0-9_\-]", "_").Trim('_');
            return s.Length > 24 ? s.Substring(0, 24) : s;
        }

        /// <summary>Writes the co-op player name into appdata\user.ltx, the game's own settings file.</summary>
        public void SetPlayerName(string name)
        {
            Directory.CreateDirectory(AppData);
            string path = Path.Combine(AppData, "user.ltx");
            // user.ltx is in the system ANSI code page; read and write it the same way.
            var lines = File.Exists(path) ? File.ReadAllLines(path, Encoding.Default).ToList() : new System.Collections.Generic.List<string>();
            lines.RemoveAll(l => l.StartsWith("xrr_player_name ", StringComparison.Ordinal));
            lines.Add("xrr_player_name " + name);
            File.WriteAllLines(path, lines, Encoding.Default);
        }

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

        public Process Launch(string joinAddress)
        {
            string args = joinAddress != null ? "-xrr_join " + joinAddress : "";
            return Process.Start(new ProcessStartInfo(Exe, args) { WorkingDirectory = Bin, UseShellExecute = false });
        }
    }
}
