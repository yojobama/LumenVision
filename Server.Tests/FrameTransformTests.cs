using System.Text.Json;
using Server;
using Xunit;

namespace Server.Tests;

[Collection("ServerSingletons")]
public class FrameTransformTests
{
    [Fact]
    public void DefaultTransformIsIdentityAndEverythingElseIsNot()
    {
        Assert.True(default(FrameTransformDto).IsIdentity);
        Assert.True(new FrameTransformDto(360, false, false, 0, 0, 0, 0).IsIdentity);
        Assert.False(new FrameTransformDto(90, false, false, 0, 0, 0, 0).IsIdentity);
        Assert.False(new FrameTransformDto(0, true, false, 0, 0, 0, 0).IsIdentity);
        Assert.False(new FrameTransformDto(0, false, false, 10, 10, 100, 80).IsIdentity);
    }

    [Fact]
    public void SourceRecordKeepsItsTransformAndOldRecordsLoadWithNone()
    {
        var source = new Source(4, "front", SourceType.Camera) { Transform = new FrameTransformDto(270, true, false, 0, 0, 0, 0) };

        var restored = JsonSerializer.Deserialize<Source>(JsonSerializer.Serialize(source));

        Assert.Equal(270, restored!.Transform!.Value.Rotation);
        Assert.True(restored.Transform.Value.FlipHorizontal);
        Assert.Null(JsonSerializer.Deserialize<Source>("""{"Id":4,"Name":"front"}""")!.Transform);
    }

    [Fact]
    public void ACalibrationIsCarriedAcrossARotationByTheNativeLayer()
    {
        var distCoeffs = new VectorDouble { -0.2, 0.05, 0.003, -0.002, 0.01 };
        var calibration = new CameraCalibrationResult(150, 140, 82, 58.5, 0.3, distCoeffs, 160, 120);

        CameraCalibrationResult rotated = ManagerWrapper.Instance.TransformCameraCalibration(
            calibration, new FrameTransformDto(90, false, false, 0, 0, 0, 0).ToNative());

        Assert.Equal(120, rotated.imageWidth);
        Assert.Equal(160, rotated.imageHeight);
        Assert.Equal(140, rotated.fx);
        Assert.Equal(150, rotated.fy);
        Assert.Equal(120 - 1 - 58.5, rotated.cx);
        Assert.Equal(82, rotated.cy);
    }

    [Theory]
    [InlineData(90, false, false)]
    [InlineData(180, false, false)]
    [InlineData(270, true, false)]
    [InlineData(90, false, true)]
    public void ACalibrationMadeOnTurnedFramesIsCarriedBackToTheCameraPixels(int rotation, bool flipH, bool flipV)
    {
        var distCoeffs = new VectorDouble { -0.2, 0.05, 0.003, -0.002, 0.01 };
        var native = new CameraCalibrationResult(150, 140, 82, 58.5, 0.3, distCoeffs, 160, 120);
        var transform = new FrameTransformDto(rotation, flipH, flipV, 0, 0, 0, 0).ToNative();

        CameraCalibrationResult turned = ManagerWrapper.Instance.TransformCameraCalibration(native, transform);
        CameraCalibrationResult back = ManagerWrapper.Instance.InverseTransformCameraCalibration(turned, transform, 160, 120);

        Assert.Equal(160, back.imageWidth);
        Assert.Equal(120, back.imageHeight);
        Assert.Equal(native.fx, back.fx, 9);
        Assert.Equal(native.fy, back.fy, 9);
        Assert.Equal(native.cx, back.cx, 9);
        Assert.Equal(native.cy, back.cy, 9);
        Assert.Equal(native.distCoeffs.ToArray(), back.distCoeffs.ToArray());
    }
}
