using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace ZoneLauncher
{
    /// <summary>AI stalkers: the host's game asks a local Ollama model. Checks that Ollama runs and has the model.</summary>
    internal static class AiNpcs
    {
        public const string Model = "llama3.2:3b";
        const string Url = "http://127.0.0.1:11434";

        static string OllamaApp => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Ollama", "ollama app.exe");

        static async Task<string> Tags()
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) })
                return await http.GetStringAsync(Url + "/api/tags");
        }

        /// <summary>Null when the AI is ready, else what the player should do.</summary>
        public static async Task<string> Check(IProgress<string> log)
        {
            string tags;
            try { tags = await Tags(); }
            catch (Exception)
            {
                if (!File.Exists(OllamaApp))
                    return "AI stalkers need Ollama (ollama.com) with the " + Model + " model. The game starts without them.";
                log.Report("Starting Ollama for the AI stalkers ...");
                Process.Start(new ProcessStartInfo(OllamaApp) { UseShellExecute = true });
                tags = null;
                for (int i = 0; i < 15 && tags == null; i++)
                {
                    await Task.Delay(1000);
                    try { tags = await Tags(); } catch (Exception) { }
                }
                if (tags == null) return "Ollama did not start; the game starts without AI stalkers.";
            }
            // The tag list names models as "llama3.2:3b"; a missing model means a one-time "ollama pull".
            if (tags.IndexOf("\"" + Model + "\"", StringComparison.OrdinalIgnoreCase) < 0)
                return "The AI model is not installed. Run once in a terminal:  ollama pull " + Model;
            return null;
        }
    }
}
