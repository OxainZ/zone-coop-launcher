# Zone Co-op Launcher

A small Windows launcher for co-op in **S.T.A.L.K.E.R. Anomaly 1.5.3**. It installs and updates the co-op build, sets your player name, and joins a friend's session in one click.

Unofficial fan tool. Not affiliated with GSC Game World or the Anomaly team.

## For players

1. Install **Anomaly 1.5.3** from https://www.moddb.com/mods/stalker-anomaly and extract it to a short path such as `C:\Games\Anomaly` (not Program Files or OneDrive).
2. Download `ZoneCoopLauncher.exe` from [Releases](../../releases/latest) and run it. It needs no install; Windows 10/11 already has what it needs.
3. Pick your Anomaly folder and click **Install / Update co-op**.
4. Enter a player name. It must differ from everyone else's in the session.
5. **Hosting:** leave **Online** ticked, click **Play / Host**, then load a save or start a new game. Your game appears on your friends' server list about 10 seconds later.
   **Joining:** pick the game under **Online games** and click **Join** (or double-click it).

No IP addresses and no port forwarding: the two games find each other through a small lobby service and then connect directly.

Everyone in a session needs the same co-op build; the launcher tells you when an update is out, and greys out games running another build.

### If a game will not connect

The direct connection is punched through both routers. That works on most home connections but not all (for example, some mobile or "carrier-grade" NAT connections). The fallback is the old way:

- the host unticks **Online** before **Play / Host**, which hosts by direct IP on UDP port 27015;
- the joiner types the host's address under **Direct IP** and clicks **Join IP**, using a virtual LAN app (Radmin VPN or Tailscale) or a forwarded UDP 27015 on the host's router.

Windows asks the host to allow the game through the firewall the first time; allow it.

## Where things go

- Co-op builds come from https://github.com/OxainZ/xray-monolith-xrRazom/releases (checksum verified).
- The first install copies your original game exes to `bin\_stock_backup`; copy them back to undo.
- Launcher settings: `%AppData%\ZoneCoopLauncher\settings.ini` (`LobbyUrl` points at another lobby).
- The lobby service is in [`lobby/`](lobby/) (a Cloudflare Worker). It only keeps the list of open games and passes the short connection-setup messages between two games; game traffic never goes through it. Like any server it sees your IP address; it also sees each game's random player id, name, map and player count, and the connection-setup messages it passes on carry the network addresses the two games use to reach each other. Nothing is stored: a game drops off the list when it closes.

## Building

.NET 8 SDK on Windows: `dotnet build -c Release`. Output: `bin\Release\net48\ZoneCoopLauncher.exe` (targets .NET Framework 4.8).
