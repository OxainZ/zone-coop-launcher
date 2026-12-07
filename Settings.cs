using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ZoneLauncher
{
    /// <summary>The launcher's own settings, kept in %AppData%\ZoneCoopLauncher\settings.ini.</summary>
    internal sealed class Settings
    {
        // Where co-op builds are published: a GitHub "owner/repo" whose latest release carries the zip.
        public const string DefaultReleaseRepo = "OxainZ/xray-monolith-xrRazom";
        // The zone lobby (lobby/ in this repo): server list and connection introductions.
        public const string DefaultLobbyUrl = "https://zone-lobby.oxainz.workers.dev";

        public string GameDir = "";
        public string PlayerName = "";
        public string LastServer = "";
        public string ReleaseRepo = DefaultReleaseRepo;
        public string LobbyUrl = DefaultLobbyUrl;
        public bool HostOnList = true;
        // Online games go only through the lobby's relay, so other players never see this PC's IP.
        public bool HideIp = false;
        // Install the newest release even when it is a pre-release (test builds for chosen testers).
        public bool TestBuilds = false;
        // When hosting: stalkers answer free-form talk through the local Ollama model.
        public bool AiNpcs = false;

        static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZoneCoopLauncher");
        static string FilePath => Path.Combine(Dir, "settings.ini");

        public static Settings Load()
        {
            var s = new Settings();
            if (!File.Exists(FilePath)) return s;
            foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
                switch (key)
                {
                    case "GameDir": s.GameDir = value; break;
                    case "PlayerName": s.PlayerName = value; break;
                    case "LastServer": s.LastServer = value; break;
                    case "ReleaseRepo": if (value.Length > 0) s.ReleaseRepo = value; break;
                    case "LobbyUrl": if (IsLobbyUrl(value)) s.LobbyUrl = value; break;
                    case "HostOnList": s.HostOnList = value != "0"; break;
                    case "HideIp": s.HideIp = value == "1"; break;
                    case "TestBuilds": s.TestBuilds = value == "1"; break;
                    case "AiNpcs": s.AiNpcs = value == "1"; break;
                }
            }
            return s;
        }

        // The lobby URL is passed on the game's command line: only a plain http(s) address.
        static bool IsLobbyUrl(string value) =>
            Uri.TryCreate(value, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            && value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0;

        public void Save()
        {
            Directory.CreateDirectory(Dir);
            var lines = new List<string>
            {
                "GameDir=" + GameDir,
                "PlayerName=" + PlayerName,
                "LastServer=" + LastServer,
                "ReleaseRepo=" + ReleaseRepo,
                "LobbyUrl=" + LobbyUrl,
                "HostOnList=" + (HostOnList ? "1" : "0"),
                "HideIp=" + (HideIp ? "1" : "0"),
                "TestBuilds=" + (TestBuilds ? "1" : "0"),
                "AiNpcs=" + (AiNpcs ? "1" : "0"),
            };
            File.WriteAllLines(FilePath, lines, Encoding.UTF8);
        }
    }
}
