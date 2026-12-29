using System.Text.Json;
using Server;
using Xunit;

namespace Server.Tests;

[Collection("ServerSingletons")]
public class AdvancedTuningTests
{
    [Fact]
    public void NothingGivenMeansNoAdvancedTuning()
    {
        Assert.Null(ApriltagAdvancedTuning.FromQuery(null, null, null, null, null, null));
        Assert.NotNull(ApriltagAdvancedTuning.FromQuery(ApriltagFamilyKind.APRILTAG_FAMILY_16H5, null, null, null, null, null));
    }

    [Fact]
    public void MergingKeepsTheOldValuesForMembersNotGiven()
    {
        var saved = new ApriltagAdvancedTuning { Family = ApriltagFamilyKind.APRILTAG_FAMILY_25H9, DecisionMargin = 20f };

        var merged = new ApriltagAdvancedTuning { DecisionMargin = 35f, MultiTag = false }.MergedOver(saved);

        Assert.Equal(ApriltagFamilyKind.APRILTAG_FAMILY_25H9, merged.Family);
        Assert.Equal(35f, merged.DecisionMargin);
        Assert.False(merged.MultiTag);
        Assert.Null(merged.QuadSigma);
    }

    [Fact]
    public void TheBlobFiltersArePartOfTheAdvancedTuning()
    {
        Assert.Null(ApriltagAdvancedTuning.FromQuery(null, null, null, null, null, null));
        Assert.NotNull(ApriltagAdvancedTuning.FromQuery(null, null, null, null, null, null, minClusterPixels: 40));

        var saved = new ApriltagAdvancedTuning { MinWhiteBlackDiff = 8, MinClusterPixels = 60, MinTagPixels = 30 };
        var merged = new ApriltagAdvancedTuning { MinClusterPixels = 90 }.MergedOver(saved);
        Assert.Equal(8, merged.MinWhiteBlackDiff);
        Assert.Equal(90, merged.MinClusterPixels);
        Assert.Equal(30, merged.MinTagPixels);

        var tuning = new ApriltagTuning();
        merged.ApplyTo(tuning);
        Assert.Equal(8, tuning.minWhiteBlackDiff);
        Assert.Equal(90, tuning.minClusterPixels);
        Assert.Equal(30, tuning.minTagPixels);
        Assert.Equal(0, new ApriltagTuning().minClusterPixels);
    }

    [Fact]
    public void TheProbeMarginIsPartOfTheAdvancedTuning()
    {
        Assert.NotNull(ApriltagAdvancedTuning.FromQuery(null, null, null, null, null, null, probeMargin: 8f));
        Assert.Null(ApriltagAdvancedTuning.FromQuery(null, null, null, null, null, null));

        var saved = new ApriltagAdvancedTuning { ProbeMargin = 8f };
        Assert.Equal(8f, new ApriltagAdvancedTuning { DecisionMargin = 10f }.MergedOver(saved).ProbeMargin);
        Assert.Equal(3f, new ApriltagAdvancedTuning { ProbeMargin = 3f }.MergedOver(saved).ProbeMargin);

        var tuning = new ApriltagTuning();
        Assert.Equal(0f, tuning.probeMargin);
        saved.ApplyTo(tuning);
        Assert.Equal(8f, tuning.probeMargin);
    }

    [Fact]
    public void TheVulkanOptionsArePartOfTheAdvancedTuning()
    {
        var saved = new ApriltagAdvancedTuning { HullQuad = true, Polish = true, Mode = ApriltagModeKind.APRILTAG_MODE_PIPELINED, PipelineDepth = 2 };
        Assert.False(saved.IsDefault);
        Assert.False(new ApriltagAdvancedTuning { SmallTagRescue = true }.IsDefault);
        Assert.False(new ApriltagAdvancedTuning { Levels = "" }.IsDefault);

        var merged = new ApriltagAdvancedTuning { Polish = false }.MergedOver(saved);
        var tuning = new ApriltagTuning();
        merged.ApplyTo(tuning);
        Assert.True(tuning.hullQuad);
        Assert.False(tuning.polish);
        Assert.Equal(ApriltagModeKind.APRILTAG_MODE_PIPELINED, tuning.mode);
        Assert.Equal(2, tuning.pipelineDepth);
    }

    [Fact]
    public void ASavedRecordKeepsItsVulkanOptions()
    {
        var saved = new ApriltagAdvancedTuning { TrackingAsync = true, Mode = ApriltagModeKind.APRILTAG_MODE_TRACKING, Levels = "1:0-40;4b" };
        var loaded = System.Text.Json.JsonSerializer.Deserialize<ApriltagAdvancedTuning>(System.Text.Json.JsonSerializer.Serialize(saved))!;
        Assert.True(loaded.TrackingAsync);
        Assert.Equal(ApriltagModeKind.APRILTAG_MODE_TRACKING, loaded.Mode);
        Assert.Equal("1:0-40;4b", loaded.Levels);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("1", true)]
    [InlineData("1:0-40;4b:40-0", true)]
    [InlineData("2;4;", true)]
    [InlineData("0", false)]
    [InlineData("9", false)]
    [InlineData("1:40-10", false)]
    [InlineData("1:5", false)]
    [InlineData("1;2;3;4;5", false)]
    [InlineData(";", false)]
    public void TheLevelListIsCheckedLikeTheNativeParser(string levels, bool valid) =>
        Assert.Equal(valid, ApriltagAdvancedTuning.IsValidLevels(levels));

    [Fact]
    public void TheGpuDeviceIsPartOfTheAdvancedTuning()
    {
        Assert.NotNull(ApriltagAdvancedTuning.FromQuery(null, null, null, null, null, null, gpuDevice: 1));

        var saved = new ApriltagAdvancedTuning { GpuDevice = 1 };
        Assert.Equal(1, new ApriltagAdvancedTuning { DecisionMargin = 10f }.MergedOver(saved).GpuDevice);
        Assert.Equal(2, new ApriltagAdvancedTuning { GpuDevice = 2 }.MergedOver(saved).GpuDevice);

        var tuning = new ApriltagTuning();
        Assert.Equal(-1, tuning.gpuDevice);
        saved.ApplyTo(tuning);
        Assert.Equal(1, tuning.gpuDevice);
    }

    [Fact]
    public void TheGpuSpeedSettingsAndTheDeviceIdentityArePartOfTheAdvancedTuning()
    {
        var saved = new ApriltagAdvancedTuning { GpuRefine = true, GpuPolish = true, CpuThreshold = true, GpuDeviceId = "abc Mali" };
        Assert.False(new ApriltagAdvancedTuning { GpuDeviceId = "" }.IsDefault);

        var tuning = new ApriltagTuning();
        new ApriltagAdvancedTuning { CpuThreshold = false }.MergedOver(saved).ApplyTo(tuning);
        Assert.True(tuning.gpuRefine);
        Assert.True(tuning.gpuPolish);
        Assert.False(tuning.cpuThreshold);
        Assert.Equal("abc Mali", tuning.gpuDeviceId);

        // a device chosen by index alone replaces the saved identity, which would otherwise win
        Assert.Equal("", new ApriltagAdvancedTuning { GpuDevice = 0 }.MergedOver(saved).GpuDeviceId);
        Assert.Equal("def", new ApriltagAdvancedTuning { GpuDevice = 1, GpuDeviceId = "def" }.MergedOver(saved).GpuDeviceId);
    }

    [Fact]
    public void RecordsSavedBeforeTheSettingsExistedStillLoad()
    {
        var sink = JsonSerializer.Deserialize<Sink>("""{"Type":0,"Id":7,"Name":"tags","ApriltagTagSize":0.1651}""");

        Assert.Null(sink!.ApriltagAdvanced);
        var older = JsonSerializer.Deserialize<ApriltagAdvancedTuning>("""{"PoseIterations":50,"MultiTag":false}""");
        Assert.False(older!.MultiTag);

        var withSettings = JsonSerializer.Deserialize<Sink>(JsonSerializer.Serialize(
            new Sink(8, "x", SinkType.ApriltagSink) { ApriltagAdvanced = new ApriltagAdvancedTuning { Family = ApriltagFamilyKind.APRILTAG_FAMILY_STANDARD41H12 } }));
        Assert.Equal(ApriltagFamilyKind.APRILTAG_FAMILY_STANDARD41H12, withSettings!.ApriltagAdvanced!.Family);
    }

    [Fact]
    public void ASinkKeepsItsAdvancedTuningAcrossABackendSwitchAndAnUpdateOverridesOnlyWhatItGives()
    {
        int id = SinkManager.Instance.AddApriltagSinkWithBackend("tags", 0.1651, ApriltagBackendKind.APRILTAG_BACKEND_CPU, 0, 0,
            advanced: new ApriltagAdvancedTuning { Family = ApriltagFamilyKind.APRILTAG_FAMILY_16H5, QuadSigma = 0.6f, DecisionMargin = 20f });
        try
        {
            ApriltagTuning first = ManagerWrapper.Instance.GetApriltagDetectorEffectiveTuning(id);
            Assert.Equal(ApriltagFamilyKind.APRILTAG_FAMILY_16H5, first.family);
            Assert.Equal(0.6f, first.quadSigma);
            Assert.Equal(20f, first.decisionMargin);

            SinkManager.Instance.SetApriltagBackend(id, ApriltagBackendKind.APRILTAG_BACKEND_CPU,
                advanced: new ApriltagAdvancedTuning { DecisionMargin = 45f, MaxHamming = 1 });

            ApriltagTuning second = ManagerWrapper.Instance.GetApriltagDetectorEffectiveTuning(id);
            Assert.Equal(ApriltagFamilyKind.APRILTAG_FAMILY_16H5, second.family);
            Assert.Equal(0.6f, second.quadSigma);
            Assert.Equal(45f, second.decisionMargin);
            Assert.Equal(1, second.maxHamming);
            Assert.True(ManagerWrapper.Instance.GetApriltagDetectorQuadSigmaSupported(id));
        }
        finally
        {
            SinkManager.Instance.DeleteSink(id);
        }
    }
}
