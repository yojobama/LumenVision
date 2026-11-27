package org.lumenvision.lib.sim;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import edu.wpi.first.apriltag.AprilTag;
import edu.wpi.first.apriltag.AprilTagFieldLayout;
import edu.wpi.first.math.geometry.Pose3d;
import edu.wpi.first.math.geometry.Rotation3d;
import edu.wpi.first.math.geometry.Transform3d;
import edu.wpi.first.math.geometry.Translation3d;
import edu.wpi.first.networktables.NetworkTableInstance;
import java.util.List;
import java.util.Optional;
import java.util.function.BooleanSupplier;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.lumenvision.lib.LumenAprilTagDetector;
import org.lumenvision.lib.LumenCoprocessor;
import org.lumenvision.lib.LumenDetector;
import org.lumenvision.lib.LumenLedMode;
import org.lumenvision.lib.LumenPoseEstimator;

// The simulation used the way a LumenVision robot uses it: LumenAprilTagDetector, LumenPoseEstimator and LumenCoprocessor, no PhotonLib names.
class LumenNativeSimTest {
    private static final String ROOT = "lumenvision";
    private static final Transform3d ROBOT_TO_CAMERA = new Transform3d(new Translation3d(0.3, 0.0, 0.5), new Rotation3d(0, -0.1, 0));
    private static final AprilTagFieldLayout LAYOUT = new AprilTagFieldLayout(
            List.of(new AprilTag(1, new Pose3d(6.0, 1.0, 0.8, new Rotation3d(0, 0, Math.PI))),
                    new AprilTag(2, new Pose3d(6.0, 1.8, 0.8, new Rotation3d(0, 0, Math.PI - 0.3)))), 16.0, 8.0);
    private static final Pose3d ROBOT = new Pose3d(3.0, 1.4, 0.0, new Rotation3d());

    private NetworkTableInstance nt;
    private LumenAprilTagDetector detector;
    private LumenCoprocessor coprocessor;
    private LumenCameraSim cameraSim;
    private LumenSim world;

    @BeforeEach
    void start() {
        nt = NetworkTableInstance.create();
        nt.startServer("", "127.0.0.1", 18821, 18822);
        LumenDetector.setVersionCheckEnabled(false);
        detector = new LumenAprilTagDetector(nt, ROOT, "front");
        coprocessor = new LumenCoprocessor(nt, ROOT);
        cameraSim = new LumenCameraSim(detector, new LumenCameraProperties().setFPS(1000));
        world = new LumenSim("test");
        world.addAprilTags(LAYOUT);
        world.addCamera(cameraSim, ROBOT_TO_CAMERA);
    }

    @AfterEach
    void stop() {
        cameraSim.close();
        detector.close();
        nt.stopServer();
        nt.close();
    }

    // runs the world each poll, as a robot's simulationPeriodic does
    private boolean waitFor(BooleanSupplier condition) {
        long deadline = System.currentTimeMillis() + 5000;
        while (System.currentTimeMillis() < deadline) {
            world.update(ROBOT);
            if (condition.getAsBoolean()) return true;
            try {
                Thread.sleep(10);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
                return false;
            }
        }
        return condition.getAsBoolean();
    }

    @Test
    void theRobotsPoseIsEstimatedFromTheSimulatedTags() {
        LumenPoseEstimator estimator = new LumenPoseEstimator(LAYOUT, ROBOT_TO_CAMERA);
        assertTrue(waitFor(() -> detector.getLatestResult().hasTargets()));
        var estimate = estimator.estimateMultiTag(detector.getLatestResult()).orElseThrow();
        assertEquals(ROBOT.getX(), estimate.getPose().getX(), 0.01);
        assertEquals(ROBOT.getY(), estimate.getPose().getY(), 0.01);
    }

    @Test
    void theCoprocessorIsSimulatedToo() {
        assertTrue(waitFor(() -> coprocessor.getBoardStatus().isPresent()));
        assertFalse(coprocessor.getBoardStatus().orElseThrow().isThrottled());
        assertTrue(waitFor(() -> coprocessor.getGraph().findCamera("front").isPresent()));
        assertEquals(LumenCoprocessor.PROTOCOL_VERSION, coprocessor.getProtocol());
        assertTrue(waitFor(() -> coprocessor.getVersionMatch().isPresent()));
        assertEquals(Optional.of(true), coprocessor.getVersionMatch());

        // a recording request is echoed back as recording, and the LED mode is applied
        assertFalse(coprocessor.isRecording());
        coprocessor.startRecording();
        coprocessor.setLed(LumenLedMode.BLINK);
        assertTrue(waitFor(() -> coprocessor.isRecording() && coprocessor.getLed() == LumenLedMode.BLINK));
        coprocessor.stopRecording();
        assertTrue(waitFor(() -> !coprocessor.isRecording()));
    }
}
