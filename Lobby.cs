using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZoneLauncher
{
    /// <summary>One open session on the lobby's server list.</summary>
    internal sealed class ServerEntry
    {
        public string Id;       // the host's player id: what the game joins by
        public string Name;
        public string Map;
        public int Players;
        public int Max;
        public string Build;
    }

    /// <summary>The zone lobby: the server list the games announce themselves on.</summary>
    internal static class Lobby
    {
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        /// <summary>The address the game connects to: the same host, over WebSocket.</summary>
        public static string GameUrl(string lobbyUrl)
        {
            string u = lobbyUrl.Trim().TrimEnd('/');
            if (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return "wss://" + u.Substring(8);
            if (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return "ws://" + u.Substring(7);
            return u;
        }

        public static async Task<List<ServerEntry>> GetServers(string lobbyUrl)
        {
            string json = await http.GetStringAsync(lobbyUrl.Trim().TrimEnd('/') + "/servers");
            var list = new List<ServerEntry>();
            foreach (var item in new JavaScriptSerializer().Deserialize<List<Dictionary<string, object>>>(json))
            {
                string Str(string k) => item.TryGetValue(k, out var v) && v != null ? v.ToString() : "";
                int Int(string k) => int.TryParse(Str(k), out int n) ? n : 0;
                list.Add(new ServerEntry
                {
                    Id = Str("id"), Name = Str("name"), Map = MapName(Str("map")),
                    Players = Int("players"), Max = Int("max"), Build = Str("build"),
                });
            }
            return list;
        }

        static readonly Dictionary<string, string> maps = new Dictionary<string, string>
        {
            ["l01_escape"] = "Cordon", ["l02_garbage"] = "Garbage", ["l03_agroprom"] = "Agroprom",
            ["l03u_agr_underground"] = "Agroprom Underground", ["l04_darkvalley"] = "Dark Valley",
            ["l04u_labx18"] = "Lab X-18", ["l05_bar"] = "Rostok", ["l06_rostok"] = "Wild Territory",
            ["l07_military"] = "Army Warehouses", ["l08_yantar"] = "Yantar", ["l08u_brainlab"] = "Lab X-16",
            ["l09_deadcity"] = "Dead City", ["l10_limansk"] = "Limansk", ["l10_radar"] = "Radar",
            ["l10_red_forest"] = "Red Forest", ["l10u_bunker"] = "Lab X-19", ["l11_hospital"] = "Deserted Hospital",
            ["l11_pripyat"] = "Pripyat Outskirts", ["l12_stancia"] = "Chernobyl NPP", ["l12_stancia_2"] = "Chernobyl NPP (north)",
            ["l13_generators"] = "Generators", ["k00_marsh"] = "Great Swamps", ["k01_darkscape"] = "Darkscape",
            ["k02_trucks_cemetery"] = "Truck Cemetery", ["zaton"] = "Zaton", ["jupiter"] = "Jupiter",
            ["pripyat"] = "Pripyat", ["jupiter_underground"] = "Jupiter Underground", ["labx8"] = "Lab X-8",
            ["y04_pole"] = "Meadow", ["loading"] = "Loading...",
        };

        static string MapName(string level) => maps.TryGetValue(level, out var nice) ? nice : level;
    }
}
