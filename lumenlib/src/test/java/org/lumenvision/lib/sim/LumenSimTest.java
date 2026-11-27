package org.lumenvision.lib.sim;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import edu.wpi.first.apriltag.AprilTag;
import edu.wpi.first.apriltag.AprilTagFieldLayout;
import edu.wpi.first.math.geometry.Pose2d;
import edu.wpi.first.math.geometry.Pose3d;
import edu.wpi.first.math.geometry.Rotation2d;
import edu.wpi.first.math.geometry.Rotation3d;
import edu.wpi.first.math.geometry.Transform3d;
import edu.wpi.first.math.geometry.Translation3d;
import edu.wpi.first.networktables.NetworkTableInstance;
import edu.wpi.first.networktables.NetworkTablesJNI;
import java.util.List;
import java.util.Optional;
import java.util.function.BooleanSupplier;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.lumenvision.lib.LumenAprilTagDetector;
import org.lumenvision.lib.LumenAprilTagResult;
import org.lumenvision.lib.LumenCoprocessor;
import org.lumenvision.lib.LumenDetector;
import org.lumenvision.lib.LumenPipelineResult;
import org.lumenvision.lib.LumenPoseEstimator;
import org.lumenvision.lib.LumenRobotPose;
import org.lumenvision.lib.LumenTrackedTarget;
import org.lumenvision.photoncompat.EstimatedRobotPose;
import org.lumenvision.photoncompat.PhotonCamera;
import org.lumenvision.photoncompat.PhotonPoseEstimator;
import org.lumenvision.photoncompat.PoseStrategy;

// The simulated camera and a PhotonCamera share one NT instance, as they do in a robot simulation, so what the robot code reads is
// exactly what the simulation published.
class LumenSimTest {
    private static final String ROOT = "lumenvision";
    private static final Transform3d ROBOT_TO_CAMERA = new Transform3d(new Translation3d(0.3, 0.0, 0.5), new Rotation3d(0, -0.1, 0));
    // tag 1 faces -X on the far wall; tag 2 is beside it, angled towards the robot
    private static final Pose3d TAG1 = new Pose3d(6.0, 1.0, 0.8, new Rotation3d(0, 0, Math.PI));
    private static final Pose3d TAG2 = new Pose3d(6.0, 1.8, 0.8, new Rotation3d(0, 0, Math.PI - 0.3));
    private static final AprilTagFieldLayout LAYOUT = new AprilTagFieldLayout(
            List.of(new AprilTag(1, TAG1), new AprilTag(2, TAG2)), 16.0, 8.0);

    private NetworkTableInstance nt;
    private PhotonCamera camera;
    private LumenDetector<LumenPipelineResult> detector;
    private LumenCameraSim cameraSim;
    private LumenSim system;

    @BeforeEach
    void start() {
        nt = NetworkTableInstance.create();
        nt.startServer("", "127.0.0.1", 18819, 18820);
        LumenDetector.setVersionCheckEnabled(false);
        camera = new PhotonCamera(nt, ROOT, "front");
        detector = camera.getLumenDetector();
        cameraSim = new LumenCameraSim(camera.getLumenDetector(), new LumenCameraProperties().setFPS(1000));
        system = new LumenSim("test");
        system.addCamera(cameraSim, ROBOT_TO_CAMERA);
    }

    @AfterEach
    void stop() {
        cameraSim.close();
        camera.close();
        nt.stopServer();
        nt.close();
    }

    private static boolean waitFor(BooleanSupplier condition) {
        long deadline = System.currentTimeMillis() + 5000;
        while (System.currentTimeMillis() < deadline) {
            if (condition.getAsBoolean()) return true;
            try {
                Thread.sleep(5);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
                return false;
            }
        }
        return condition.getAsBoolean();
    }

    // runs one simulation step and returns the result it produced
    private LumenPipelineResult step(Pose2d robot) {
        long before = detector.getLatestResult().getSequenceId();
        try {
            Thread.sleep(3); // longer than the 1 ms frame interval
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        }
        system.update(robot);
        assertTrue(waitFor(() -> detector.getLatestResult().getSequenceId() > before));
        return detector.getLatestResult();
    }

    @Test
    void aTagStraightAheadIsReportedWithTheGroundTruthTransform() {
        system.addAprilTags(LAYOUT);
        Pose2d robot = new Pose2d(3.0, 1.0, new Rotation2d());
        LumenPipelineResult result = step(robot);

        LumenTrackedTarget target = result.getTargets().stream().filter(t -> t.getFiducialId() == 1).findFirst().orElseThrow();
        Pose3d cameraPose = new Pose3d(robot).transformBy(ROBOT_TO_CAMERA);
        Transform3d expected = new Transform3d(cameraPose, TAG1);
        assertEquals(expected.getX(), target.getBestCameraToTarget().getX(), 1e-4);
        assertEquals(expected.getY(), target.getBestCameraToTarget().getY(), 1e-4);
        assertEquals(expected.getZ(), target.getBestCameraToTarget().getZ(), 1e-4);
        assertEquals(0.0, expected.getRotation().minus(target.getBestCameraToTarget().getRotation()).getAngle(), 1e-4);
        assertEquals(0.0, target.getPoseAmbiguity(), 1e-9);
        assertTrue(target.getArea() > 0);
        assertEquals(4, target.getDetectedCorners().size());
    }

    @Test
    void yawIsPositiveToTheLeftAndPitchPositiveUp() {
        system.addVisionTargets(new LumenSimTarget(new Pose3d(6.0, 2.0, 2.0, new Rotation3d(0, 0, Math.PI)), LumenTargetModel.kAprilTag36h11, 9));
        LumenPipelineResult result = step(new Pose2d(3.0, 1.0, new Rotation2d()));

        LumenTrackedTarget target = result.getBestTarget().orElseThrow();
        assertTrue(target.getYaw() > 0, "a tag to the left has positive yaw");
        assertTrue(target.getPitch() > 0, "a tag above the camera has positive pitch");
    }

    @Test
    void aTagSeenFromBehindOrOutsideTheViewIsNotDetected() {
        system.addVisionTargets(new LumenSimTarget(new Pose3d(6.0, 1.0, 0.8, new Rotation3d()), LumenTargetModel.kAprilTag36h11, 1)); // faces away
        assertFalse(step(new Pose2d(3.0, 1.0, new Rotation2d())).hasTargets());

        system.clearVisionTargets();
        system.addVisionTargets(new LumenSimTarget(TAG1, LumenTargetModel.kAprilTag36h11, 1)); // in front, but the robot faces away from it
        assertFalse(step(new Pose2d(3.0, 1.0, Rotation2d.fromDegrees(180))).hasTargets());
    }

    @Test
    void twoTagsGiveAMultiTagResultTheEstimatorTurnsBackIntoTheRobotPose() {
        system.addAprilTags(LAYOUT);
        Pose2d robot = new Pose2d(3.0, 1.2, Rotation2d.fromDegrees(10));
        LumenPipelineResult result = step(robot);
        assertTrue(result.getMultiTagResult().isPresent());
        assertEquals(List.of(1, 2), result.getMultiTagResult().get().getFiducialIds().stream().sorted().toList());

        PhotonPoseEstimator estimator = new PhotonPoseEstimator(LAYOUT, PoseStrategy.MULTI_TAG_PNP_ON_COPROCESSOR, camera, ROBOT_TO_CAMERA);
        EstimatedRobotPose estimate = estimator.update().orElseThrow();
        assertEquals(PoseStrategy.MULTI_TAG_PNP_ON_COPROCESSOR, estimate.strategy);
        assertEquals(robot.getX(), estimate.estimatedPose.getX(), 1e-6);
        assertEquals(robot.getY(), estimate.estimatedPose.getY(), 1e-6);
    }

    @Test
    void anAprilTagDetectorReadsTheSimulationAndItsEstimatorGivesTheRobotPose() {
        system.addAprilTags(LAYOUT);
        Pose2d robot = new Pose2d(3.0, 1.2, Rotation2d.fromDegrees(10));
        try (LumenAprilTagDetector tags = new LumenAprilTagDetector(nt, ROOT, "front")) {
            step(robot);
            assertTrue(waitFor(() -> tags.getLatestResult().getMultiTagResult().isPresent()));
            LumenAprilTagResult result = tags.getLatestResult();
            assertEquals(List.of(1, 2), result.getTargets().stream().map(t -> t.getFiducialId()).sorted().toList());
            assertTrue(result.getTargets().stream().allMatch(t -> t.hasPose()));
            // the simulation publishes the node as an AprilTag detector in its graph
            assertEquals(Optional.of("ApriltagSink"), tags.getNodeKind());

            LumenRobotPose pose = new LumenPoseEstimator(LAYOUT, ROBOT_TO_CAMERA).estimateMultiTag(result).orElseThrow();
            assertEquals(robot.getX(), pose.getPose().getX(), 1e-6);
            assertEquals(robot.getY(), pose.getPose().getY(), 1e-6);
            assertEquals(result.getTimestampSeconds(), pose.getTimestampSeconds());
            assertEquals(2, pose.getTargetsUsed().size());
        }
    }

    @Test
    void severalSimulatedCamerasShareOneGraph() {
        system.addAprilTags(LAYOUT);
        try (LumenAprilTagDetector rear = new LumenAprilTagDetector(nt, ROOT, "rear cam");
                LumenCameraSim rearSim = new LumenCameraSim(rear, new LumenCameraProperties().setFPS(1000));
                LumenAprilTagDetector front = new LumenAprilTagDetector(nt, ROOT, "front")) {
            system.addCamera(rearSim, ROBOT_TO_CAMERA);
            step(new Pose2d(3.0, 1.2, new Rotation2d()));
            // both read their own node from the one graph, whichever camera published it last
            assertTrue(waitFor(() -> {
                front.getLatestResult();
                rear.getLatestResult();
                return front.getNodeKind().isPresent() && rear.getNodeKind().isPresent();
            }));
            assertEquals(2, new LumenCoprocessor(nt, ROOT).getGraph().getNodes().stream().filter(n -> n.isAprilTagDetector()).count());
            system.removeCamera(rearSim);
        }
    }

    @Test
    void theMultiTagPoseFollowsTheLayoutOrigin() {
        LAYOUT.setOrigin(AprilTagFieldLayout.OriginPosition.kRedAllianceWallRightSide);
        try {
            system.addAprilTags(LAYOUT);
            // the robot stands 3 m in front of tag 1 (in the red-origin frame the layout now reports), facing it
            Pose3d tag = LAYOUT.getTagPose(1).orElseThrow();
            Pose3d front = tag.transformBy(new Transform3d(new Translation3d(3.0, 0, 0), new Rotation3d(0, 0, Math.PI)));
            Pose2d placed = new Pose2d(front.getX(), front.getY(), front.toPose2d().getRotation());
            step(placed);

            PhotonPoseEstimator estimator = new PhotonPoseEstimator(LAYOUT, PoseStrategy.MULTI_TAG_PNP_ON_COPROCESSOR, camera, ROBOT_TO_CAMERA);
            Optional<EstimatedRobotPose> estimate = estimator.update();
            assertTrue(estimate.isPresent());
            assertEquals(placed.getX(), estimate.get().estimatedPose.getX(), 1e-6);
            assertEquals(placed.getY(), estimate.get().estimatedPose.getY(), 1e-6);
            assertEquals(0.0, estimate.get().estimatedPose.getZ(), 1e-6);
        } finally {
            LAYOUT.setOrigin(AprilTagFieldLayout.OriginPosition.kBlueAllianceWallRightSide);
        }
    }

    @Test
    void theConstrainedSolveRunsOnceTheEstimatorPublishesItsSeed() {
        system.addAprilTags(LAYOUT);
        Pose2d robot = new Pose2d(3.0, 1.2, Rotation2d.fromDegrees(10));
        PhotonPoseEstimator estimator = new PhotonPoseEstimator(LAYOUT, PoseStrategy.CONSTRAINED_SOLVEPNP, camera, ROBOT_TO_CAMERA);
        estimator.setReferencePose(new Pose2d(2.5, 1.0, new Rotation2d()));

        EstimatedRobotPose[] constrained = new EstimatedRobotPose[1];
        assertTrue(waitFor(() -> {
            estimator.update(); // publishes the seed and mount each call
            step(robot);
            Optional<EstimatedRobotPose> estimate = estimator.update(camera.getLatestResult()).filter(e -> e.strategy == PoseStrategy.CONSTRAINED_SOLVEPNP);
            estimate.ifPresent(e -> constrained[0] = e);
            return estimate.isPresent();
        }));
        assertEquals(robot.getX(), constrained[0].estimatedPose.getX(), 1e-6);
        assertEquals(robot.getY(), constrained[0].estimatedPose.getY(), 1e-6);
        assertEquals(robot.getRotation().getRadians(), constrained[0].estimatedPose.getRotation().getZ(), 1e-6);
    }

    @Test
    void theFrameIntervalAndFpsLimitGateHowOftenResultsAreProduced() {
        LumenCameraSim slow = new LumenCameraSim(camera.getLumenDetector(), new LumenCameraProperties().setFPS(10));
        try {
            long now = NetworkTablesJNI.now();
            assertTrue(slow.update(now, new Pose3d(), List.of()));
            assertFalse(slow.update(now + 50_000, new Pose3d(), List.of()));
            assertTrue(slow.update(now + 100_000, new Pose3d(), List.of()));
        } finally {
            slow.close();
        }
    }

    @Test
    void resultsAreStampedWithTheCaptureTimeAndCarryTheLatency() {
        LumenCameraSim laggy = new LumenCameraSim(camera.getLumenDetector(), new LumenCameraProperties().setAvgLatencyMs(80));
        try {
            long before = detector.getLatestResult().getSequenceId();
            long now = NetworkTablesJNI.now();
            assertTrue(laggy.update(now, new Pose3d(), List.of()));
            assertTrue(waitFor(() -> detector.getLatestResult().getSequenceId() > before));

            LumenPipelineResult result = detector.getLatestResult();
            assertEquals(80.0, result.getLatencyMillis(), 1e-6);
            assertEquals((now - 80_000) / 1e6, result.getTimestampSeconds(), 1e-3);
        } finally {
            laggy.close();
        }
    }

    @Test
    void cornerNoiseMovesTheReportedCornersOnly() {
        LumenCameraSim noisy = new LumenCameraSim(camera.getLumenDetector(), new LumenCameraProperties().setCalibError(2.0, 0.0));
        noisy.setRandomSeed(1);
        try {
            long before = detector.getLatestResult().getSequenceId();
            assertTrue(noisy.update(NetworkTablesJNI.now(), new Pose3d(3.0, 1.0, 0.8, new Rotation3d()), List.of(new LumenSimTarget(TAG1, LumenTargetModel.kAprilTag36h11, 1))));
            assertTrue(waitFor(() -> detector.getLatestResult().getSequenceId() > before));

            LumenTrackedTarget target = detector.getLatestResult().getBestTarget().orElseThrow();
            assertEquals(3.0, target.getBestCameraToTarget().getX(), 1e-4);
        } finally {
            noisy.close();
        }
    }

    @Test
    void theMinAreaRectOfAnAxisAlignedSquareIsThatSquare() {
        double[] rect = new double[8];
        double angle = LumenCameraSim.minAreaRect(new double[] { 0, 10, 10, 10, 10, 0, 0, 0 }, rect);
        assertEquals(0.0, angle, 1e-9);
        double minX = Double.MAX_VALUE, maxX = -Double.MAX_VALUE;
        for (int i = 0; i < 4; i++) {
            minX = Math.min(minX, rect[i * 2]);
            maxX = Math.max(maxX, rect[i * 2]);
        }
        assertEquals(10.0, maxX - minX, 1e-9);
    }
}
