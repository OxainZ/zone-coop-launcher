using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ZoneLauncher
{
    internal sealed class MainForm : Form
    {
        readonly Settings settings = Settings.Load();

        readonly TextBox gameDir = new TextBox { Dock = DockStyle.Fill };
        readonly Button browse = new Button { Text = "Browse...", AutoSize = true };
        readonly TextBox playerName = new TextBox { Dock = DockStyle.Fill, MaxLength = 24 };
        readonly Label status = new Label { AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        readonly Button update = new Button { Text = "Install / Update co-op", AutoSize = true };
        readonly Label modsStatus = new Label { AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        readonly Button mods = new Button { Text = "Install mods", AutoSize = true };
        readonly Button findFiles = new Button { Text = "Find files...", AutoSize = true, Visible = false };

        readonly ListView servers = new ListView
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
            HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable,
        };
        readonly Label listStatus = new Label { AutoSize = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = SystemColors.GrayText };
        readonly Button refresh = new Button { Text = "Refresh", AutoSize = true };
        readonly Button join = new Button { Text = "Join", AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold) };

        readonly CheckBox hostOnList = new CheckBox { Text = "Online: list my game for friends (untick to host by direct IP)", AutoSize = true, Dock = DockStyle.Fill };
        readonly CheckBox aiNpcs = new CheckBox { Text = "AI stalkers you can talk to (when you host; needs Ollama with " + AiNpcs.Model + ")", AutoSize = true, Dock = DockStyle.Fill };
        readonly CheckBox testBuilds = new CheckBox { Text = "Test builds (newest, untested co-op versions: everyone in a game must be on the same one)", AutoSize = true, Dock = DockStyle.Fill };
        readonly CheckBox hideIp = new CheckBox { Text = "Hide my IP from other players (online games go through the relay: a little more ping)", AutoSize = true, Dock = DockStyle.Fill };
        readonly Button play = new Button { Text = "Play / Host", AutoSize = true };
        readonly TextBox server = new TextBox { Dock = DockStyle.Fill };
        readonly Button joinIp = new Button { Text = "Join IP", AutoSize = true };
        readonly TextBox log = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
        readonly Timer autoRefresh = new Timer { Interval = 10000 };
        // An optional tip jar: the engine is GSC's under non-commercial terms, so nothing is ever sold or unlocked by it.
        public const string DonateUrl = "https://cash.app/$Oxain";
        readonly LinkLabel support = new LinkLabel
        {
            Text = "Fireside is free and always will be. Enjoying it? Tip the developer: Cash App $Oxain (optional, nothing is locked).",
            AutoSize = true, Dock = DockStyle.Fill
        };

        ReleaseInfo latest;
        bool busy, listing;

        public MainForm()
        {
            Text = "Fireside — STALKER Anomaly co-op (1.5.3)";
            ClientSize = new Size(680, 560);
            MinimumSize = new Size(600, 480);
            Font = SystemFonts.MessageBoxFont;

            servers.Columns.Add("Server", 260);
            servers.Columns.Add("Map", 170);
            servers.Columns.Add("Players", 70);
            servers.Columns.Add("Build", 110);

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(10) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            int row = 0;
            var styles = new List<RowStyle>();
            void Add(string label, Control a, Control b = null, float percent = 0)
            {
                if (label != null) grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
                grid.Controls.Add(a, label == null ? 0 : 1, row);
                if (label == null) grid.SetColumnSpan(a, b == null ? 3 : 2);
                if (b != null) grid.Controls.Add(b, 2, row);
                styles.Add(percent > 0 ? new RowStyle(SizeType.Percent, percent) : new RowStyle(SizeType.AutoSize));
                row++;
            }
            Add("Anomaly 1.5.3 folder", gameDir, browse);
            Add("Your player name", playerName);
            Add("Co-op build", status, update);
            Add("Mods", modsStatus, Buttons(findFiles, mods));
            Add(null, new Label { Text = "Online games", AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold) });
            Add(null, servers, null, 65);
            Add(null, listStatus, Buttons(refresh, join));
            Add(null, hostOnList, play);
            Add(null, hideIp);
            Add(null, aiNpcs);
            Add(null, testBuilds);
            Add("Direct IP (optional)", server, joinIp);
            Add(null, log, null, 35);
            support.LinkArea = new LinkArea(support.Text.IndexOf("Cash App"), "Cash App $Oxain".Length);
            Add(null, support);
            foreach (var s in styles) grid.RowStyles.Add(s);
            Controls.Add(grid);

            gameDir.Text = settings.GameDir;
            playerName.Text = settings.PlayerName;
            server.Text = settings.LastServer;
            hostOnList.Checked = settings.HostOnList;
            hideIp.Checked = settings.HideIp;
            hideIp.CheckedChanged += (s, e) => { settings.HideIp = hideIp.Checked; settings.Save(); };
            aiNpcs.Checked = settings.AiNpcs;
            aiNpcs.CheckedChanged += (s, e) => { settings.AiNpcs = aiNpcs.Checked; settings.Save(); };
            testBuilds.Checked = settings.TestBuilds;
            // Switching channel installs that channel's newest build (or goes back to the normal one).
            testBuilds.CheckedChanged += async (s, e) =>
            {
                settings.TestBuilds = testBuilds.Checked; settings.Save();
                latest = null;
                await CheckForUpdate();
                await AutoInstall();
            };

            browse.Click += (s, e) => BrowseForGame();
            gameDir.Leave += (s, e) => { settings.GameDir = gameDir.Text.Trim(); settings.Save(); Refresh_(); };
            update.Click += async (s, e) => await InstallLatest();
            mods.Click += async (s, e) => await InstallMods();
            findFiles.Click += (s, e) => FindFiles();
            refresh.Click += async (s, e) => await RefreshServers();
            join.Click += (s, e) => JoinSelected();
            servers.DoubleClick += (s, e) => JoinSelected();
            servers.SelectedIndexChanged += (s, e) => Refresh_();
            joinIp.Click += (s, e) => JoinIp();
            support.LinkClicked += (s, e) =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(DonateUrl) { UseShellExecute = true }); }
                catch (Exception ex) { Log("Could not open the browser: " + ex.Message + " (" + DonateUrl + ")"); }
            };
            play.Click += (s, e) => Launch(null);
            autoRefresh.Tick += async (s, e) => { if (ContainsFocus) await RefreshServers(); };
            Shown += async (s, e) =>
            {
                Refresh_();
                // The launcher updates itself first: a newer one may install co-op builds differently.
                try { if (await SelfUpdate.Run(new Progress<string>(Log))) { Close(); return; } }
                catch (Exception ex) { Log("Could not check for a launcher update: " + ex.Message); }
                autoRefresh.Start();
                await Task.WhenAll(CheckForUpdate(), RefreshServers());
                await AutoInstall();
            };
        }

        static FlowLayoutPanel Buttons(params Control[] controls)
        {
            var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            panel.Controls.AddRange(controls);
            return panel;
        }

        GameInstall Game => new GameInstall(gameDir.Text.Trim());
        void Log(string line) => log.AppendText(DateTime.Now.ToString("HH:mm:ss ") + line + Environment.NewLine);

        void Refresh_()
        {
            var game = Game;
            string problem = game.Problem();
            string installed = problem == null ? game.InstalledVersion() : "";
            if (problem != null) status.Text = problem;
            else if (installed.Length == 0) status.Text = "Not installed yet";
            else if (latest != null && latest.Tag != installed) status.Text = $"{installed} installed - update {latest.Tag} available";
            else status.Text = $"{installed} installed";
            bool ready = problem == null && game.CoopInstalled;
            update.Enabled = !busy && problem == null;
            mods.Enabled = (!busy || waitingForDownloads) && problem == null;
            modsStatus.Text = problem != null ? "" : ModStatus(game);
            play.Enabled = joinIp.Enabled = !busy && ready;
            join.Enabled = !busy && ready && servers.SelectedItems.Count == 1;
        }

        async Task RefreshServers()
        {
            if (listing) return;
            listing = true;
            refresh.Enabled = false;
            try
            {
                var list = await Lobby.GetServers(settings.LobbyUrl);
                string selected = servers.SelectedItems.Count == 1 ? ((ServerEntry)servers.SelectedItems[0].Tag).Id : null;
                string mine = Game.Problem() == null ? Game.InstalledVersion() : "";
                servers.BeginUpdate();
                try
                {
                    servers.Items.Clear();
                    foreach (var entry in list)
                    {
                        var item = new ListViewItem(new[] { entry.Name, entry.Map, $"{entry.Players}/{entry.Max}", entry.Build }) { Tag = entry };
                        if (mine.Length > 0 && entry.Build != mine) item.ForeColor = SystemColors.GrayText;
                        servers.Items.Add(item);
                        if (entry.Id == selected) item.Selected = true;
                    }
                }
                finally { servers.EndUpdate(); }
                listStatus.Text = list.Count == 0
                    ? "No games online right now. Your friend's game shows here once they load a save with hosting on."
                    : $"{list.Count} online - updated {DateTime.Now:HH:mm:ss}";
            }
            catch (Exception ex) { listStatus.Text = "Server list unavailable: " + ex.Message; }
            listing = false;
            refresh.Enabled = true;
            Refresh_();
        }

        void BrowseForGame()
        {
            using (var dlg = new FolderBrowserDialog { Description = "Select your Anomaly 1.5.3 folder (the one with AnomalyLauncher.exe)" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                gameDir.Text = dlg.SelectedPath;
                settings.GameDir = dlg.SelectedPath;
                settings.Save();
                Refresh_();
                _ = AutoInstall();
            }
        }

        async Task CheckForUpdate()
        {
            try
            {
                latest = await Updater.GetLatest(settings.ReleaseRepo, settings.TestBuilds);
                Log($"Latest co-op build: {latest.Tag}");
            }
            catch (Exception ex) { Log("Could not check for updates: " + ex.Message); }
            Refresh_();
        }

        /// <summary>At start: installs the latest co-op build when the game folder lacks it or has an older one.</summary>
        async Task AutoInstall()
        {
            var game = Game;
            if (latest == null || busy || game.Problem() != null || game.IsRunning()) return;
            if (game.InstalledVersion() == latest.Tag)
            {
                if (!ModCatalog.AutoModsMissing(game)) return;
                busy = true; Refresh_();
                try { await ModCatalog.Install(game, new HashSet<string>(), new Progress<string>(Log)); }
                catch (Exception ex) { Log("Mod install failed: " + ex.Message); }
                busy = false; Refresh_();
                return;
            }
            Log(game.InstalledVersion().Length == 0 ? $"Installing co-op build {latest.Tag} ..." : $"Updating co-op to {latest.Tag} ...");
            await InstallLatest();
        }

        async Task InstallLatest()
        {
            var game = Game;
            if (game.Problem() != null) return;
            busy = true; Refresh_();
            try
            {
                if (latest == null) latest = await Updater.GetLatest(settings.ReleaseRepo, settings.TestBuilds);
                await Updater.Install(game, latest, new Progress<string>(Log));
                // The co-op release rewrites files some mods replace (shader files of Screen Space Shaders and
                // Enhanced Shaders), so mods go back on top; the automatic ones (MCM) install here too.
                await ModCatalog.Install(game, new HashSet<string>(), new Progress<string>(Log));
            }
            catch (Exception ex)
            {
                Log("Install failed: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Install failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            busy = false; Refresh_();
        }

        static string ModStatus(GameInstall game)
        {
            var have = ModCatalog.Installed(game);
            if (have.Count == 0) return "None: HD shaders, Enhanced Shaders, Boomsticks and Sharpsticks";
            return string.Join(", ", ModCatalog.All.Where(m => have.Contains(m.Id)).Select(m => m.Name));
        }

        bool waitingForDownloads;

        /// <summary>Opens the page of every mod whose download is missing, waits for the files to land in
        /// Downloads, then installs all of them in order.</summary>
        /// <summary>The player points at downloads the launcher did not find; their folders are searched from then on.</summary>
        void FindFiles()
        {
            using (var dlg = new OpenFileDialog { Multiselect = true, Title = "Pick the downloaded mod files",
                                                  Filter = "Mod downloads (*.zip;*.7z)|*.zip;*.7z", InitialDirectory = ModCatalog.Downloads })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                foreach (var f in dlg.FileNames)
                {
                    var mod = ModCatalog.ModForFile(f);
                    if (mod == null) { Log($"{Path.GetFileName(f)} is not one of the mods the launcher installs."); continue; }
                    ModCatalog.AddSearchDir(Path.GetDirectoryName(f));
                    Log($"Found {mod.Name}: {f}");
                }
            }
        }

        string lastCrashOffered;

        /// <summary>After the game closes: if it stopped on an error, offer the log, zipped on the Desktop, to send.</summary>
        void OfferCrashReport(GameInstall game)
        {
            string log;
            try { log = game.CrashedLog(); } catch (IOException) { return; }
            if (log == null) return;
            string stamp = log + File.GetLastWriteTimeUtc(log).Ticks;
            if (stamp == lastCrashOffered) return;
            lastCrashOffered = stamp;
            Log("The game stopped on an error.");
            if (MessageBox.Show(this, "The game stopped on an error. Save a crash report (the game's log) to your Desktop, " +
                    "so you can send it to whoever runs your co-op setup?", "Game crashed", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            try
            {
                string zip = game.SaveCrashReport(log);
                Log("Crash report saved: " + zip);
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + zip + "\"");
            }
            catch (Exception ex) { Log("Could not save the crash report: " + ex.Message); }
        }

        async Task InstallMods()
        {
            var game = Game;
            if (busy || game.Problem() != null) return;
            if (waitingForDownloads) { waitingForDownloads = false; Log("Stopped waiting for downloads."); return; }
            if (game.IsRunning()) { MessageBox.Show(this, "Close the game first.", "Mods"); return; }

            var missing = ModCatalog.All.Where(m => !m.Auto && ModCatalog.FindDownload(m) == null).ToList();
            if (missing.Count > 0)
            {
                string list = string.Join("\n", missing.Select(m => $"- {m.Name} ({m.Hint})"));
                if (MessageBox.Show(this, $"These mods are not downloaded yet:\n\n{list}\n\nThe launcher opens their pages. Click Download on each and leave the files as they are (don't unzip them): " +
                        "the launcher installs everything once they are all there. If it doesn't notice a finished download, click \"Find files...\" and pick it.",
                        "Mods", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                foreach (var m in missing)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(m.Page) { UseShellExecute = true });

                waitingForDownloads = true;
                mods.Text = "Stop waiting";
                findFiles.Visible = true;
                Log("Waiting for the downloads to finish. Looking in: " + string.Join("; ", ModCatalog.SearchDirs()));
                var sizes = new Dictionary<string, long>();
                while (waitingForDownloads)
                {
                    await Task.Delay(3000);
                    try { foreach (var name in await ModCatalog.RescueStalledDownloads()) Log($"{name}: the browser got stuck at the end of the download; the launcher took the finished file."); }
                    catch (Exception ex) { Log("Could not check stuck downloads: " + ex.Message); }
                    bool allStable = true;
                    var dirs = ModCatalog.SearchDirs();
                    foreach (var m in ModCatalog.All.Where(x => !x.Auto))
                    {
                        string f = ModCatalog.FindDownload(m, dirs);
                        if (f == null) { allStable = false; continue; }
                        long size = new FileInfo(f).Length;
                        if (!sizes.TryGetValue(f, out long before) || before != size) allStable = false;
                        sizes[f] = size;
                    }
                    if (allStable) break;
                }
                mods.Text = "Install mods";
                findFiles.Visible = false;
                if (!waitingForDownloads) return;
                waitingForDownloads = false;
            }

            busy = true; Refresh_();
            try
            {
                await ModCatalog.Install(game, new HashSet<string>(ModCatalog.All.Select(m => m.Id)), new Progress<string>(Log));
                Log("Mods installed. Everyone in a session needs the same mods: your friends click \"Install mods\" too.");
            }
            catch (Exception ex)
            {
                Log("Mod install failed: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Mod install failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            busy = false; Refresh_();
        }

        void JoinSelected()
        {
            if (servers.SelectedItems.Count != 1) return;
            var entry = (ServerEntry)servers.SelectedItems[0].Tag;
            if (busy || Game.Problem() != null || !Game.CoopInstalled) return;
            if (!GameInstall.IsPlayerId(entry.Id)) return;
            string mine = Game.InstalledVersion();
            if (entry.Build != mine)
            {
                MessageBox.Show(this, $"{entry.Name} runs co-op build {entry.Build}, you have {(mine.Length > 0 ? mine : "none")}. " +
                    "Everyone in a session needs the same build: update with \"Install / Update co-op\", or ask the host to.", "Different build");
                return;
            }
            if (entry.Players >= entry.Max)
            {
                MessageBox.Show(this, $"{entry.Name} is full ({entry.Players}/{entry.Max}).", "Server full");
                return;
            }
            Launch(entry.Id, entry.Name);
        }

        void JoinIp()
        {
            string address = GameInstall.NormaliseAddress(server.Text);
            if (address == null)
            {
                MessageBox.Show(this, "Enter the host's IPv4 address, for example 26.12.34.56 or 26.12.34.56:27015. " +
                    "(The host must have the Online box unticked.)", "Server address");
                server.Focus();
                return;
            }
            server.Text = address;
            Launch(address, address);
        }

        async void Launch(string joinTarget, string joinLabel = null)
        {
            var game = Game;
            if (busy || game.Problem() != null || !game.CoopInstalled) return;
            string name = GameInstall.CleanName(playerName.Text);
            if (name.Length == 0)
            {
                MessageBox.Show(this, "Enter a player name. It must differ from everyone else's in the session.", "Player name");
                playerName.Focus();
                return;
            }
            playerName.Text = name;

            if (latest != null && latest.Tag != game.InstalledVersion())
            {
                var answer = MessageBox.Show(this,
                    $"A newer co-op build ({latest.Tag}) is out. Everyone in a session needs the same build, so install it first?",
                    "Update available", MessageBoxButtons.YesNoCancel);
                if (answer == DialogResult.Cancel) return;
                if (answer == DialogResult.Yes) { _ = InstallLatest(); return; }
            }

            if (!GameInstall.VcRuntimeOk())
            {
                var answer = MessageBox.Show(this,
                    "The co-op build needs a newer Microsoft Visual C++ runtime (2015-2026, x64) than this PC has. " +
                    "Without it the game may not start or may crash when connecting.\n\n" +
                    "Download Microsoft's installer now? Run it, then click Play again.",
                    "Visual C++ runtime", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (answer == DialogResult.Yes)
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(GameInstall.VcRuntimeUrl) { UseShellExecute = true }); }
                    catch (Exception ex) { Log("Could not open the download: " + ex.Message); }
                    return;
                }
                if (answer == DialogResult.Cancel) return;
                // No: start anyway.
            }

            if (ModCatalog.InstallIncomplete(game))
            {
                MessageBox.Show(this, "The last mod install did not finish, so the game's files are a mix of versions and it would fail to start " +
                    "(\"shader compilation failed\"). Click \"Install mods\" and wait for \"Mods installed.\" first.", "Mods not finished", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Play hosts (online or by IP) once a save loads; a joining game must not open a session of its own.
            bool host = joinTarget == null;
            settings.PlayerName = name;
            settings.LastServer = server.Text.Trim();
            settings.GameDir = gameDir.Text.Trim();
            settings.HostOnList = hostOnList.Checked;
            settings.HideIp = hideIp.Checked;
            settings.Save();
            // Optional ReShade look; a failed download must not stop the game starting.
            busy = true; Refresh_();   // no second launch while the effects download
            try { await ReShadeLook.Apply(game, new Progress<string>(Log)); }
            catch (Exception ex) { Log("Could not add the ReShade look (the game starts without it): " + ex.Message); }
            bool ai = false;
            if (host && aiNpcs.Checked)
            {
                busy = true; Refresh_();
                string problem = await AiNpcs.Check(new Progress<string>(Log));
                busy = false; Refresh_();
                if (problem != null) Log(problem);
                else { ai = true; Log("AI stalkers are on: talk to a stalker and pick \"Let's just talk\"."); }
            }
            try
            {
                game.WriteCoopSettings(name, host, hostOnList.Checked, ai);
                var process = game.Launch(joinTarget, settings.LobbyUrl, hideIp.Checked);
                process.EnableRaisingEvents = true;
                process.Exited += (s, e) => BeginInvoke(new Action(() => OfferCrashReport(game)));
                if (joinTarget != null) Log($"Starting the game and joining {joinLabel} as {name} ...");
                else if (hostOnList.Checked) Log($"Starting the game as {name}. Load a save or start a new game: it then shows on the server list for your friends.");
                else Log($"Starting the game as {name}, hosting by direct IP on port {GameInstall.DefaultPort}.");
                // Direct-IP games connect straight to an address: the relay cannot hide it there.
                bool directIp = joinTarget != null ? GameInstall.NormaliseAddress(joinTarget) != null : !hostOnList.Checked;
                if (hideIp.Checked) Log(directIp ? "Note: \"Hide my IP\" only works for online (server list) games, not direct IP."
                                                 : "Your IP is hidden: this game connects only through the relay.");
            }
            catch (Exception ex) { Log("Could not start the game: " + ex.Message); }
        }
    }
}
