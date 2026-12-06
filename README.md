# Zone Co-op Launcher

A small Windows launcher for co-op in **S.T.A.L.K.E.R. Anomaly 1.5.3**. It installs and updates the co-op build, sets your player name, and joins a friend's session in one click.

Unofficial fan tool. Not affiliated with GSC Game World or the Anomaly team.

## For players

1. Install **Anomaly 1.5.3** from https://www.moddb.com/mods/stalker-anomaly and extract it to a short path such as `C:\Games\Anomaly` (not Program Files or OneDrive).
2. Download `ZoneCoopLauncher.exe` from [Releases](../../releases/latest) and run it. It needs no install; Windows 10/11 already has what it needs.
3. Pick your Anomaly folder and click **Install / Update co-op**.
4. Enter a player name. It must differ from everyone else's in the session.
5. **Joining:** type the host's IP address and click **Join**.
   **Hosting:** click **Play / Host**, load or start a game, and turn on hosting in **Settings → xrRazom Co-op** (untick "Host via Steam ID"). Give your friends your IP address.

Everyone in a session needs the same co-op build; the launcher tells you when an update is out.

### Playing over the internet

The current build connects by IP address only. Use one of:

- a virtual LAN app (Radmin VPN or Tailscale): everyone joins the same network and uses the host's address from that app;
- port forwarding: the host forwards **UDP 27015** on their router to their PC and shares their public IP.

Windows asks the host to allow the game through the firewall the first time; allow it.

## Where things go

- Co-op builds come from https://github.com/OxainZ/xray-monolith-xrRazom/releases (checksum verified).
- The first install copies your original game exes to `bin\_stock_backup`; copy them back to undo.
- Launcher settings: `%AppData%\ZoneCoopLauncher\settings.ini`.

## Building

.NET 8 SDK on Windows: `dotnet build -c Release`. Output: `bin\Release\net48\ZoneCoopLauncher.exe` (targets .NET Framework 4.8).
