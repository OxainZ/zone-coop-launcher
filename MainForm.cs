using System;
using System.Drawing;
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
        readonly TextBox server = new TextBox { Dock = DockStyle.Fill };
        readonly Button join = new Button { Text = "Join", AutoSize = true, Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold) };
        readonly Button play = new Button { Text = "Play / Host", AutoSize = true };
        readonly TextBox log = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };

        ReleaseInfo latest;
        bool busy;

        public MainForm()
        {
            Text = "Zone Co-op Launcher (Anomaly 1.5.3)";
            ClientSize = new Size(640, 420);
            MinimumSize = new Size(560, 380);
            Font = SystemFonts.MessageBoxFont;

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(10) };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            int row = 0;
            void Add(string label, Control a, Control b = null)
            {
                grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
                grid.Controls.Add(a, 1, row);
                if (b != null) grid.Controls.Add(b, 2, row);
                row++;
            }
            Add("Anomaly 1.5.3 folder", gameDir, browse);
            Add("Your player name", playerName);
            Add("Co-op build", status, update);
            Add("Server address", server, join);
            Add("", new Label { Text = "IP or IP:port given by the host (default port 27015)", AutoSize = true, ForeColor = SystemColors.GrayText }, play);
            grid.Controls.Add(log, 0, row);
            grid.SetColumnSpan(log, 3);
            grid.RowStyles.Clear();
            for (int i = 0; i < row; i++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(grid);

            gameDir.Text = settings.GameDir;
            playerName.Text = settings.PlayerName;
            server.Text = settings.LastServer;

            browse.Click += (s, e) => BrowseForGame();
            gameDir.Leave += (s, e) => { settings.GameDir = gameDir.Text.Trim(); settings.Save(); Refresh_(); };
            update.Click += async (s, e) => await InstallLatest();
            join.Click += (s, e) => Launch(true);
            play.Click += (s, e) => Launch(false);
            AcceptButton = join;
            Shown += async (s, e) => { Refresh_(); await CheckForUpdate(); };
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
            join.Enabled = play.Enabled = !busy && ready;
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
            }
        }

        async Task CheckForUpdate()
        {
            try
            {
                latest = await Updater.GetLatest(settings.ReleaseRepo);
                Log($"Latest co-op build: {latest.Tag}");
            }
            catch (Exception ex) { Log("Could not check for updates: " + ex.Message); }
            Refresh_();
        }

        async Task InstallLatest()
        {
            var game = Game;
            if (game.Problem() != null) return;
            busy = true; Refresh_();
            try
            {
                if (latest == null) latest = await Updater.GetLatest(settings.ReleaseRepo);
                await Updater.Install(game, latest, new Progress<string>(Log));
            }
            catch (Exception ex)
            {
                Log("Install failed: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Install failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            busy = false; Refresh_();
        }

        void Launch(bool joining)
        {
            var game = Game;
            string name = GameInstall.CleanName(playerName.Text);
            if (name.Length == 0)
            {
                MessageBox.Show(this, "Enter a player name. It must differ from everyone else's in the session.", "Player name");
                playerName.Focus();
                return;
            }
            playerName.Text = name;

            string address = null;
            if (joining)
            {
                address = GameInstall.NormaliseAddress(server.Text);
                if (address == null)
                {
                    MessageBox.Show(this, "Enter the host's IPv4 address, for example 26.12.34.56 or 26.12.34.56:27015.", "Server address");
                    server.Focus();
                    return;
                }
                server.Text = address;
            }

            if (latest != null && latest.Tag != game.InstalledVersion())
            {
                var answer = MessageBox.Show(this,
                    $"A newer co-op build ({latest.Tag}) is out. Everyone in a session needs the same build, so install it first?",
                    "Update available", MessageBoxButtons.YesNoCancel);
                if (answer == DialogResult.Cancel) return;
                if (answer == DialogResult.Yes) { _ = InstallLatest(); return; }
            }

            settings.PlayerName = name;
            settings.LastServer = server.Text.Trim();
            settings.GameDir = gameDir.Text.Trim();
            settings.Save();
            try
            {
                game.SetPlayerName(name);
                game.Launch(address);
                Log(joining ? $"Starting the game and joining {address} as {name} ..." : $"Starting the game as {name} ...");
            }
            catch (Exception ex) { Log("Could not start the game: " + ex.Message); }
        }
    }
}
