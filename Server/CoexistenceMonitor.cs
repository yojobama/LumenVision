using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;

namespace Server
{
    // LumenVision and PhotonVision can be installed on the same board, but they cannot both have the cameras (or the NPU) at once. Rather than
    // forcing one off, this notices a running PhotonVision, logs a warning when it appears (and a note when it is gone) and publishes an alert
    // that the state channel carries to the web UI. Detection scans /proc for a process whose command line names photonvision (its jar, however
    // it was started), so it needs no privileges and reports nothing where /proc does not exist.
    public sealed class CoexistenceMonitor : BackgroundService
    {
        public static CoexistenceMonitor Instance { get; } = new CoexistenceMonitor("/proc", TimeSpan.FromSeconds(10), LogHub.Instance);

        public const string PhotonVisionAlert =
            "PhotonVision is running on this board. LumenVision and PhotonVision both want exclusive use of the cameras, so use only one at a time: " +
            "stop PhotonVision (sudo systemctl disable --now photonvision) or stop the LumenVision cameras.";

        private readonly string procRoot;
        private readonly TimeSpan interval;
        private readonly LogHub log;
        private volatile string[] alerts = Array.Empty<string>();
        private bool photonSeen;

        public CoexistenceMonitor(string procRoot, TimeSpan interval, LogHub log)
        {
            this.procRoot = procRoot;
            this.interval = interval;
            this.log = log;
        }

        // What the web UI shows: empty while nothing is wrong.
        public string[] Alerts => alerts;

        // Whether any process under procRoot (a /proc layout: numeric folders holding a NUL-separated "cmdline") names photonvision.
        public static bool IsPhotonVisionRunning(string procRoot, int? ignorePid = null)
        {
            try
            {
                if (!Directory.Exists(procRoot)) return false;
                foreach (string dir in Directory.EnumerateDirectories(procRoot))
                {
                    string name = Path.GetFileName(dir);
                    if (!int.TryParse(name, out int pid) || pid == ignorePid) continue;
                    string cmdline;
                    try { cmdline = File.ReadAllText(Path.Combine(dir, "cmdline")); }
                    catch (IOException) { continue; } // the process ended while we looked
                    catch (UnauthorizedAccessException) { continue; }
                    if (cmdline.Contains("photonvision", StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return false;
        }

        // One check: updates Alerts and logs on a change only (not every poll).
        public void Poll()
        {
            bool running = IsPhotonVisionRunning(procRoot, Environment.ProcessId);
            if (running && !photonSeen)
                log.Add(LogSeverity.Warning, "server", "PhotonVision is running on this board as well. " + PhotonVisionAlert);
            else if (!running && photonSeen)
                log.Add(LogSeverity.Info, "server", "PhotonVision is no longer running on this board.");
            photonSeen = running;
            alerts = running ? new[] { PhotonVisionAlert } : Array.Empty<string>();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try { Poll(); }
                catch (Exception ex) { Console.WriteLine($"Checking for PhotonVision failed: {ex.Message}"); }
                try { await Task.Delay(interval, stoppingToken); }
                catch (OperationCanceledException) { return; }
            }
        }
    }
}
