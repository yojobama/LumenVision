using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Server.Tests;

public class CoexistenceMonitorTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lumen-coexist-" + Guid.NewGuid().ToString("N"));
    private readonly LogHub log;

    public CoexistenceMonitorTests()
    {
        Directory.CreateDirectory(root);
        log = new LogHub(new RollingLogFile(Path.Combine(root, "logs")), 100);
    }

    public void Dispose()
    {
        log.File.Close();
        Directory.Delete(root, true);
    }

    // a fake /proc: one numeric folder per process holding its NUL-separated command line
    private void Process(int pid, params string[] args)
    {
        string dir = Path.Combine(root, "proc", pid.ToString());
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "cmdline"), string.Join("\0", args) + "\0");
    }

    private void Exit(int pid) => Directory.Delete(Path.Combine(root, "proc", pid.ToString()), true);

    private CoexistenceMonitor Monitor()
    {
        Directory.CreateDirectory(Path.Combine(root, "proc"));
        return new CoexistenceMonitor(Path.Combine(root, "proc"), TimeSpan.FromSeconds(10), log);
    }

    [Fact]
    public void NothingIsReportedWhenPhotonVisionIsNotRunning()
    {
        Process(1, "/sbin/init");
        Process(200, "/opt/lumenvision/Server");
        var monitor = Monitor();
        monitor.Poll();
        Assert.Empty(monitor.Alerts);
        Assert.Empty(log.Recent(10, LogSeverity.Warning));
    }

    [Fact]
    public void ARunningPhotonVisionIsAlertedAndLoggedOnce()
    {
        Process(300, "/usr/bin/java", "-jar", "/opt/photonvision/photonvision.jar");
        var monitor = Monitor();
        monitor.Poll();
        monitor.Poll();
        monitor.Poll();
        Assert.Single(monitor.Alerts);
        Assert.Contains("PhotonVision", monitor.Alerts[0]);
        var warnings = log.Recent(10, LogSeverity.Warning);
        Assert.Single(warnings);
        Assert.Contains("PhotonVision is running", warnings[0].Message);
    }

    [Fact]
    public void TheAlertClearsAndIsLoggedWhenPhotonVisionStops()
    {
        Process(300, "java", "-jar", "photonvision.jar");
        var monitor = Monitor();
        monitor.Poll();
        Exit(300);
        monitor.Poll();
        Assert.Empty(monitor.Alerts);
        Assert.Contains("no longer running", log.Recent(10).Last().Message);
        // and it alerts again if it comes back
        Process(301, "java", "-jar", "photonvision.jar");
        monitor.Poll();
        Assert.Single(monitor.Alerts);
        Assert.Equal(2, log.Recent(10, LogSeverity.Warning).Count);
    }

    [Fact]
    public void AMissingProcFolderReportsNothing()
    {
        var monitor = new CoexistenceMonitor(Path.Combine(root, "no-such-proc"), TimeSpan.FromSeconds(10), log);
        monitor.Poll();
        Assert.Empty(monitor.Alerts);
    }
}
