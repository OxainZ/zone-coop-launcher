# Fireside Launcher (STALKER Anomaly co-op)

A small Windows launcher for co-op in **S.T.A.L.K.E.R. Anomaly 1.5.3**. It installs and updates the co-op build, sets your player name, and joins a friend's session in one click.

Unofficial fan tool. Not affiliated with GSC Game World or the Anomaly team.

## For players

1. Install **Anomaly 1.5.3** from https://www.moddb.com/mods/stalker-anomaly and extract it to a short path such as `C:\Games\Anomaly` (not Program Files or OneDrive).
2. Download `ZoneCoopLauncher.exe` from [Releases](../../releases/latest) and run it. It needs no install; Windows 10/11 already has what it needs.
3. Pick your Anomaly folder and click **Install / Update co-op**.
4. Enter a player name. It must differ from everyone else's in the session.
5. **Hosting:** leave **Online** ticked, click **Play / Host**, then load a save or start a new game. Your game appears on your friends' server list about 10 seconds later.
   **Joining:** pick the game under **Online games** and click **Join** (or double-click it).

No IP addresses, port forwarding or VPN: the games find each other through a small lobby service.

Everyone in a session needs the same co-op build; the launcher tells you when an update is out, and greys out games running another build.

### How the connection is made

The games first try to connect directly, through both routers. Where that is impossible (strict or carrier-grade NAT, mobile hotspots, networks that block game traffic) they connect through Cloudflare's relay instead, over UDP, TCP or TLS on port 443. This happens automatically. Each player's log (`appdata\logs\xray_<name>.log`) says which was used: `route=direct` or `route=relay`.

**Direct IP** is still there for LAN games: the host unticks **Online** before **Play / Host** (UDP port 27015), and the joiner types the address and clicks **Join IP**.

Windows may ask to allow the game through the firewall the first time; allow it.

## Where things go

- Co-op builds come from https://github.com/OxainZ/xray-monolith-xrRazom/releases (checksum verified).
- The first install copies your original game exes to `bin\_stock_backup`; copy them back to undo.
- Launcher settings: `%AppData%\ZoneCoopLauncher\settings.ini` (`LobbyUrl` points at another lobby).
- The lobby service is in [`lobby/`](lobby/) (a Cloudflare Worker). It only keeps the list of open games and passes the short connection-setup messages between two games, and hands each game a 48-hour pass for Cloudflare's relay. Game traffic goes directly between players, or through the relay when no direct path exists; it never goes through the lobby. Like any server it sees your IP address; it also sees each game's random player id, name, map and player count, and the connection-setup messages it passes on carry the network addresses the two games use to reach each other. Nothing is stored: a game drops off the list when it closes.

## Building

.NET 8 SDK on Windows: `dotnet build -c Release`. Output: `bin\Release\net48\ZoneCoopLauncher.exe` (targets .NET Framework 4.8).

## Credits and support

Fireside is built on [xrRazom](https://www.moddb.com/mods/xrrazom-stalker-anomaly-co-op) (the Anomaly co-op engine fork), the Anomaly modded exes, and S.T.A.L.K.E.R. Anomaly. The X-Ray engine belongs to GSC Game World and is used under its non-commercial terms, so Fireside is free and nothing in it is ever sold or locked.

If you enjoy it, you can tip the developer: [Cash App $Oxain](https://cash.app/$Oxain). It is entirely optional. Please support the authors of the mods Fireside installs as well.
