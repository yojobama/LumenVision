using System;
using System.IO;
using Xunit;

namespace Server.Tests;

public class ActiveGraphMarkerTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "lumen-graphs-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }

    private void Profile(string name)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name + ".json"), "{}");
    }

    [Fact]
    public void NothingIsActiveUntilOneIsSet()
    {
        Assert.Null(new ActiveGraphMarker(dir).Get());
        Directory.CreateDirectory(dir);
        Assert.Null(new ActiveGraphMarker(dir).Get());
    }

    [Fact]
    public void TheLastProfileSetIsTheActiveOneAndSurvivesARestart()
    {
        Profile("auto-tags");
        Profile("teleop-notes");
        new ActiveGraphMarker(dir).Set("auto-tags");
        Assert.Equal("auto-tags", new ActiveGraphMarker(dir).Get());
        new ActiveGraphMarker(dir).Set("teleop-notes");
        Assert.Equal("teleop-notes", new ActiveGraphMarker(dir).Get()); // a fresh instance: read from disk
    }

    [Fact]
    public void AProfileThatNoLongerExistsIsNotActive()
    {
        Profile("match");
        var marker = new ActiveGraphMarker(dir);
        marker.Set("match");
        File.Delete(Path.Combine(dir, "match.json"));
        Assert.Null(marker.Get());
    }

    [Fact]
    public void TheMarkerFileIsNotListedAsAProfile()
    {
        Profile("match");
        new ActiveGraphMarker(dir).Set("match");
        // the profile list takes *.json only; the marker is ".active"
        Assert.Equal(new[] { "match.json" }, Array.ConvertAll(Directory.GetFiles(dir, "*.json"), Path.GetFileName));
    }
}
