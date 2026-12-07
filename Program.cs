using System;
using System.IO;
using System.Windows.Forms;

namespace ZoneLauncher
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // Headless: "ZoneCoopLauncher.exe --install <Anomaly folder>" installs the latest
            // build and writes the log to stdout-less install_log.txt beside the exe (for testing).
            if (args.Length == 2 && args[0] == "--install") return HeadlessInstall(args[1]);

            SelfUpdate.CleanupOld();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        static int HeadlessInstall(string gameDir)
        {
            string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "install_log.txt");
            using (var log = new StreamWriter(logPath, false))
            {
                void Log(string s) { log.WriteLine(s); log.Flush(); }
                try
                {
                    var game = new GameInstall(gameDir);
                    string problem = game.Problem();
                    if (problem != null) { Log("FAIL " + problem); return 2; }
                    var s = Settings.Load(); var rel = Updater.GetLatest(s.ReleaseRepo, s.TestBuilds).GetAwaiter().GetResult();
                    Log("latest " + rel.Tag);
                    // Synchronous progress: Progress<T> would post to a missing UI thread.
                    Updater.Install(game, rel, new SyncProgress(Log)).GetAwaiter().GetResult();
                    Log("OK installed " + game.InstalledVersion());
                    return 0;
                }
                catch (Exception ex) { Log("FAIL " + ex); return 1; }
            }
        }

        sealed class SyncProgress : IProgress<string>
        {
            readonly Action<string> action;
            public SyncProgress(Action<string> a) { action = a; }
            public void Report(string value) => action(value);
        }
    }
}
