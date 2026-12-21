using System.Runtime.CompilerServices;
using System.Text.Json;
using Server;
using Server.Web;
using Xunit;

namespace Server.Tests;

// The Server singletons read and write their JSON files relative to the working directory, so it is set to a
// scratch directory before any of them is first touched.
internal static class TestEnvironment
{
    [ModuleInitializer]
    internal static void UseScratchDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lumenvision-server-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Environment.CurrentDirectory = dir;
    }
}

[Collection("ServerSingletons")]
public class CalibrationResultPersistenceTests
{
    private static CameraCalibrationResult MonoResult(int width, int height, double fx) =>
        new(fx, fx, width / 2.0, height / 2.0, 0.3, new VectorDouble(), width, height);

    [Fact]
    public void TheTwoHalvesOfASplitCameraAreStoredSeparately()
    {
        // both halves share the camera's path and (here) a resolution, so the store keys each by path plus its half
        string left = "/dev/video-split-test#left", right = "/dev/video-split-test#right";

        CalibrationManager.Instance.SaveResult(left, MonoResult(1920, 1080, 900));
        CalibrationManager.Instance.SaveResult(right, MonoResult(1920, 1080, 910));

        Assert.Equal(900, CalibrationManager.Instance.GetLatest(left, 1920, 1080)!.Result.fx);
        Assert.Equal(910, CalibrationManager.Instance.GetLatest(right, 1920, 1080)!.Result.fx);
        Assert.Null(CalibrationManager.Instance.GetLatest("/dev/video-split-test", 1920, 1080));
    }

    [Fact]
    public void ACalibrationKeyIsTheDevicePathAndNothingForASourceWithoutADevice()
    {
        var camera = new Source(1, "cam", SourceType.Camera) { CameraHardwareInfo = new CameraHardwareInfo { path = "/dev/video-key-test" } };
        var file = new Source(2, "file", SourceType.ImageFile);
        var orphanHalf = new Source(3, "half", SourceType.Crop) { CropParentId = 987654, CropLayout = "left" };

        Assert.Equal("/dev/video-key-test", CalibrationManager.KeyFor(camera));
        Assert.Null(CalibrationManager.KeyFor(file));
        Assert.Null(CalibrationManager.KeyFor(orphanHalf)); // its camera is not there
        Assert.Null(CalibrationManager.KeyFor(null));
    }

    [Fact]
    public void CameraResultIsSavedUnderTheCameraPathAndResolution()
    {
        string path = "/dev/video-persist-test";
        CalibrationManager.Instance.SaveResult(path, MonoResult(1280, 720, 900));

        var stored = CalibrationManager.Instance.GetLatest(path, 1280, 720);
        Assert.NotNull(stored);
        Assert.Equal(900, stored!.Result.fx);
        Assert.Null(CalibrationManager.Instance.GetLatest(path, 640, 480));
        Assert.Null(CalibrationManager.Instance.GetLatest("/dev/other-camera", 1280, 720));
    }

    [Fact]
    public void SavingAgainAtTheSameResolutionReplacesTheEarlierResult()
    {
        string path = "/dev/video-replace-test";
        CalibrationManager.Instance.SaveResult(path, MonoResult(640, 480, 500));
        CalibrationManager.Instance.SaveResult(path, MonoResult(640, 480, 520));

        Assert.Single(CalibrationManager.Instance.GetAll(), c => c.CameraPath == path && c.Result.imageWidth == 640);
        Assert.Equal(520, CalibrationManager.Instance.GetLatest(path, 640, 480)!.Result.fx);
    }

    [Fact]
    public void ResultWithoutACameraPathIsNotPersisted()
    {
        int before = CalibrationManager.Instance.GetAll().Count;
        CalibrationManager.Instance.SaveResult(null, MonoResult(320, 240, 300));
        Assert.Equal(before, CalibrationManager.Instance.GetAll().Count);
    }

    [Fact]
    public void StereoResultIsSavedUnderBothCameraPaths()
    {
        var result = new StereoCalibrationResult { imageWidth = 1280, imageHeight = 720, baselineMeters = 0.06 };
        StereoCalibrationManager.Instance.SaveResult("/dev/video-left", "/dev/video-right", result);
        StereoCalibrationManager.Instance.SaveResult("/dev/video-left", null, result);

        var stored = StereoCalibrationManager.Instance.GetLatest("/dev/video-left", "/dev/video-right", 1280, 720);
        Assert.NotNull(stored);
        Assert.Equal(0.06, stored!.Result.baselineMeters);
        Assert.DoesNotContain(StereoCalibrationManager.Instance.GetAll(), c => c.RightCameraPath == "");
    }
}

[Collection("ServerSingletons")]
public class CalibrationSessionTests
{
    [Fact]
    public void StartingOnAnUnknownSourceIsNotFound()
    {
        var ex = Assert.Throws<ApiException>(() =>
            CalibrationSessionManager.Instance.StartCamera(987654, CalibrationBoardType.BOARD_CHECKERBOARD, 6, 9, 0.025f, 0.018f, 10));
        Assert.Equal(404, ex.StatusCode);
    }

    [Fact]
    public void ThePreviewOfASessionIsAWebRtcSinkNotAnMjpegOne()
    {
        int calibrator = ManagerWrapper.Instance.CreateCameraCalibrator(CalibrationBoardType.BOARD_CHECKERBOARD, 7, 11, 0.0159f, 0.018f, 10);
        int preview = -1;
        try
        {
            preview = CalibrationSessionManager.CreatePreview(calibrator, out int fallback);

            if (fallback < 0) Assert.NotEmpty(ManagerWrapper.Instance.GetWebRTCSinkStatus(preview)); // only a WebRTC sink has signalling status
            else Assert.Equal(preview, fallback); // a build without WebRTC previews through MJPEG, and says so
        }
        finally
        {
            if (preview >= 0) ManagerWrapper.Instance.DeleteSink(preview);
            ManagerWrapper.Instance.DeleteSink(calibrator);
        }
    }

    [Fact]
    public void AnUnknownSessionIsNotFoundAndStoppingItIsANoOp()
    {
        Assert.Equal(404, Assert.Throws<ApiException>(() => CalibrationSessionManager.Instance.Get(987654)).StatusCode);
        CalibrationSessionManager.Instance.Stop(987654);
        Assert.Empty(CalibrationSessionManager.Instance.GetAll());
    }
}

[Collection("ServerSingletons")]
public class LegacyCalibrationSinkTests
{
    // Calibration used to be a graph node (SinkType 3 and 6); older data.json files still contain those records.
    [Fact]
    public void LoadDropsLegacyCalibrationSinkRecords()
    {
        var data = new
        {
            Sinks = new object[]
            {
                new { Id = 3, Name = "old camera calibration", Type = 3 },
                new { Id = 4, Name = "old stereo calibration", Type = 6 },
            },
            Sources = Array.Empty<object>(),
        };
        File.WriteAllText("data.json", JsonSerializer.Serialize(data));

        DB.Instance.Load();

        Assert.Empty(SinkManager.Instance.getAllSinkIds());
    }
}
