package org.lumenvision.photoncompat.sim;

import edu.wpi.first.math.Matrix;
import edu.wpi.first.math.geometry.Rotation2d;
import edu.wpi.first.math.numbers.N1;
import edu.wpi.first.math.numbers.N3;
import edu.wpi.first.math.numbers.N8;
import org.lumenvision.lib.sim.LumenCameraProperties;

/** PhotonLib's name for {@link LumenCameraProperties}, kept so a team migrating from PhotonLib changes only its imports. */
public class SimCameraProperties extends LumenCameraProperties {
    public SimCameraProperties() {
        super();
    }

    @Override
    public SimCameraProperties setCalibration(int width, int height, Rotation2d fovDiag) {
        super.setCalibration(width, height, fovDiag);
        return this;
    }

    @Override
    public SimCameraProperties setCalibration(int width, int height, Matrix<N3, N3> cameraMatrix, Matrix<N8, N1> distCoeffs) {
        super.setCalibration(width, height, cameraMatrix, distCoeffs);
        return this;
    }

    @Override
    public SimCameraProperties setCalibError(double avgErrorPixels, double errorStdDevPixels) {
        super.setCalibError(avgErrorPixels, errorStdDevPixels);
        return this;
    }

    @Override
    public SimCameraProperties setFPS(double fps) {
        super.setFPS(fps);
        return this;
    }

    @Override
    public SimCameraProperties setAvgLatencyMs(double avgLatencyMs) {
        super.setAvgLatencyMs(avgLatencyMs);
        return this;
    }

    @Override
    public SimCameraProperties setLatencyStdDevMs(double latencyStdDevMs) {
        super.setLatencyStdDevMs(latencyStdDevMs);
        return this;
    }

    @Override
    public SimCameraProperties setMinTargetAreaPixels(double pixels) {
        super.setMinTargetAreaPixels(pixels);
        return this;
    }

    public static SimCameraProperties PERFECT_90DEG() {
        return new SimCameraProperties();
    }

    public static SimCameraProperties LIFECAM_320_240() {
        return new SimCameraProperties().setCalibration(320, 240, Rotation2d.fromDegrees(68.5)).setCalibError(0.35, 0.10).setFPS(15)
                .setAvgLatencyMs(35).setLatencyStdDevMs(5);
    }

    public static SimCameraProperties LIFECAM_640_480() {
        return new SimCameraProperties().setCalibration(640, 480, Rotation2d.fromDegrees(68.5)).setCalibError(0.25, 0.08).setFPS(15)
                .setAvgLatencyMs(35).setLatencyStdDevMs(8);
    }

    public static SimCameraProperties LL2_640_480() {
        return new SimCameraProperties().setCalibration(640, 480, Rotation2d.fromDegrees(75.7)).setCalibError(0.25, 0.08).setFPS(30)
                .setAvgLatencyMs(30).setLatencyStdDevMs(6);
    }

    public static SimCameraProperties LL2_960_720() {
        return new SimCameraProperties().setCalibration(960, 720, Rotation2d.fromDegrees(75.7)).setCalibError(0.35, 0.10).setFPS(18)
                .setAvgLatencyMs(45).setLatencyStdDevMs(8);
    }

    public static SimCameraProperties OV9281_1280_800() {
        return new SimCameraProperties().setCalibration(1280, 800, Rotation2d.fromDegrees(80)).setCalibError(0.25, 0.08).setFPS(60)
                .setAvgLatencyMs(20).setLatencyStdDevMs(4);
    }
}
