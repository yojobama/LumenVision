package org.lumenvision.lib;

import static org.junit.jupiter.api.Assertions.assertArrayEquals;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import org.wpilib.math.linalg.Matrix;
import org.wpilib.math.geometry.Pose2d;
import org.wpilib.math.geometry.Rotation2d;
import org.wpilib.math.geometry.Rotation3d;
import org.wpilib.math.geometry.Transform3d;
import org.wpilib.math.geometry.Translation3d;
import org.wpilib.math.numbers.N1;
import org.wpilib.math.numbers.N3;
import org.wpilib.math.numbers.N8;
import org.wpilib.networktables.BooleanPublisher;
import org.wpilib.networktables.DoublePublisher;
import org.wpilib.networktables.IntegerPublisher;
import org.wpilib.networktables.IntegerSubscriber;
import org.wpilib.networktables.NetworkTableInstance;
import org.wpilib.networktables.NetworkTablesJNI;
import org.wpilib.networktables.PubSubOption;
import org.wpilib.networktables.RawPublisher;
import org.wpilib.networktables.StringPublisher;
import org.wpilib.networktables.BooleanSubscriber;
import org.wpilib.networktables.DoubleArrayPublisher;
import org.wpilib.networktables.DoubleArraySubscriber;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.file.Files;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.List;
import java.util.Optional;
import java.util.function.BooleanSupplier;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;

// A NetworkTables server, a simulated coprocessor client and the robot-side detectors, all in this JVM.
class LumenDetectorTest {
    private static final int NT4_PORT = 18810;
    private static final String ROOT = "lumenvision";

    private NetworkTableInstance server;
    private NetworkTableInstance coprocessor;
    private NetworkTableInstance robot;
    private LumenAprilTagDetector camera;
    private LumenCoprocessor lumenCoprocessor;

    @BeforeEach
    void start() {
        server = NetworkTableInstance.create();
        server.startServer("", "127.0.0.1", "", NT4_PORT);
        coprocessor = NetworkTableInstance.create();
        coprocessor.setServer("127.0.0.1", NT4_PORT);
        coprocessor.startClient("coprocessor");
        robot = NetworkTableInstance.create();
        robot.setServer("127.0.0.1", NT4_PORT);
        robot.startClient("robot");
        LumenDetector.setVersionCheckEnabled(false);
        camera = new LumenAprilTagDetector(robot, ROOT, "front");
        lumenCoprocessor = new LumenCoprocessor(robot, ROOT);
        // timestamps are only meaningful across instances once each has synchronised its clock with the server
        assertTrue(waitFor(() -> robot.isConnected() && coprocessor.isConnected()
                && robot.getServerTimeOffset().isPresent() && coprocessor.getServerTimeOffset().isPresent()));
    }

    @AfterEach
    void stop() {
        camera.close();
        robot.stopClient();
        coprocessor.stopClient();
        server.stopServer();
        robot.close();
        coprocessor.close();
        server.close();
    }

    private static boolean waitFor(BooleanSupplier condition) {
        long deadline = System.currentTimeMillis() + 5000;
        while (System.currentTimeMillis() < deadline) {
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

    private static byte[] golden() throws IOException {
        return Files.readAllBytes(Paths.get("..", "tests", "data", "packet_v2.bin"));
    }

    // the golden packet with a different sequence id (bytes 2..9)
    private static byte[] withSequence(byte[] packet, long sequenceId) {
        byte[] copy = packet.clone();
        ByteBuffer.wrap(copy).putLong(2, sequenceId);
        return copy;
    }

    private RawPublisher resultPublisher(String cameraTable) {
        // like the coprocessor's publisher: every value is sent, not just the latest per send period
        return coprocessor.getRawTopic("/" + ROOT + "/" + cameraTable + "/result").publish("raw",
                new PubSubOption.SendAll(true), new PubSubOption.KeepDuplicates(true));
    }

    @Test
    void latestResultCarriesTheFramesCaptureTimeNotItsArrivalTime() throws IOException {
        try (RawPublisher pub = resultPublisher("front")) {
            long captureMicros = NtTime.nowMicros() - 500_000; // captured half a second ago
            pub.set(golden(), NtTime.toNt(captureMicros));

            assertTrue(waitFor(() -> camera.getLatestResult().getSequenceId() == 42));
            LumenAprilTagResult result = camera.getLatestResult();

            // the golden packet holds a tag and an object detection; an AprilTag detector reads the tag
            assertEquals(1, result.getTargets().size());
            assertEquals(12.345, result.getLatencyMillis(), 1e-9);
            assertTrue(result.getMultiTagResult().isPresent());
            // the robot's clock matches the coprocessor's to within the sync error; it is well before "now", unlike an arrival stamp
            double nowSeconds = NtTime.nowMicros() / 1e6;
            assertEquals(captureMicros / 1e6, result.getTimestampSeconds(), 0.15);
            assertTrue(nowSeconds - result.getTimestampSeconds() > 0.3);
            assertEquals(result.getCaptureTimestampMicros() + 12345, result.getPublishTimestampMicros());
        }
    }

    @Test
    void everyPartOfAResultCarriesTheFramesCaptureTime() throws IOException {
        try (RawPublisher pub = resultPublisher("front")) {
            pub.set(golden(), NtTime.toNt(NtTime.nowMicros() - 250_000));

            assertTrue(waitFor(() -> camera.getLatestResult().getSequenceId() == 42));
            LumenAprilTagResult result = camera.getLatestResult();
            double captured = result.getTimestampSeconds();
            assertTrue(captured > 0);

            LumenMultiTagResult multiTag = camera.getMultiTagResult().orElseThrow();
            assertEquals(captured, multiTag.getTimestampSeconds());
            assertEquals(12.345, multiTag.getLatencyMillis(), 1e-9);
            LumenConstrainedResult constrained = result.getConstrainedResult().orElseThrow();
            assertEquals(captured, constrained.getTimestampSeconds());
            assertEquals(12.345, constrained.getLatencyMillis(), 1e-9);
            for (LumenAprilTagTarget target : result.getTargets()) {
                assertEquals(captured, target.getTimestampSeconds());
                assertEquals(12.345, target.getLatencyMillis(), 1e-9);
            }
        }
    }

    @Test
    void theBoardStatusIsReadWithTheTimeItWasPublished() {
        assertTrue(lumenCoprocessor.getBoardStatus().isEmpty());

        try (StringPublisher pub = coprocessor.getStringTopic("/" + ROOT + "/.status").publish()) {
            long publishedMicros = NtTime.nowMicros();
            pub.set("{\"uptimeSeconds\":12.5,\"nodeCount\":2,\"serverTimeOffsetUs\":-1234,\"cpuUsagePercent\":37.5,"
                    + "\"cpuTemperatureC\":61.2,\"temperaturesC\":{\"soc-thermal\":61.2,\"npu-thermal\":66.5},\"throttled\":true,"
                    + "\"ramUsedMB\":4096,\"ramTotalMB\":16384,\"diskUsedPercent\":42,\"diskFreeMB\":51200,\"boardUptimeSeconds\":3600}",
                    NtTime.toNt(publishedMicros));

            assertTrue(waitFor(() -> lumenCoprocessor.getBoardStatus().isPresent()));
            LumenBoardStatus status = lumenCoprocessor.getBoardStatus().orElseThrow();
            assertEquals(publishedMicros / 1e6, status.getTimestampSeconds(), 0.15);
            assertEquals(37.5, status.getCpuUsagePercent());
            assertEquals(61.2, status.getCpuTemperatureCelsius());
            assertEquals(List.of("soc-thermal", "npu-thermal"), new ArrayList<>(status.getTemperaturesCelsius().keySet()));
            assertEquals(66.5, status.getMaxTemperatureCelsius());
            assertTrue(status.isThrottled());
            assertEquals(4096, status.getRamUsedMegabytes());
            assertEquals(16384, status.getRamTotalMegabytes());
            assertEquals(25.0, status.getRamUsagePercent(), 1e-9);
            assertEquals(42, status.getDiskUsedPercent());
            assertEquals(51200, status.getDiskFreeMegabytes());
            assertEquals(3600, status.getBoardUptimeSeconds());
            assertEquals(12.5, status.getServiceUptimeSeconds());
            assertEquals(2, status.getActiveNodeCount());
            assertEquals(-1234, status.getServerTimeOffsetMicros().orElseThrow());

            // a newer value replaces it
            pub.set("{\"uptimeSeconds\":13.0,\"nodeCount\":0,\"serverTimeOffsetUs\":null}");
            assertTrue(waitFor(() -> lumenCoprocessor.getBoardStatus().orElseThrow().getServiceUptimeSeconds() == 13.0));
        }
    }

    @Test
    void eachKindOfDetectorReadsItsOwnKindOfTarget() throws IOException {
        try (LumenObjectDetector objects = new LumenObjectDetector(robot, ROOT, "front"); RawPublisher pub = resultPublisher("front")) {
            pub.set(golden(), NetworkTablesJNI.now());
            assertTrue(waitFor(() -> camera.getLatestResult().getSequenceId() == 42 && objects.getLatestResult().getSequenceId() == 42));

            LumenAprilTagTarget tag = camera.getLatestResult().getBestTarget().orElseThrow();
            assertEquals(3, tag.getFiducialId());
            assertTrue(tag.hasPose());
            assertEquals(0.125, tag.getPoseAmbiguity(), 1e-9);
            assertEquals(0.5, tag.getBestCameraToTarget().getX(), 1e-6);

            LumenObjectDetectionResult result = objects.getLatestResult();
            assertEquals(1, result.getTargets().size());
            LumenDetectedObject object = result.getBestTarget().orElseThrow();
            assertEquals(5, object.getClassId());
            assertEquals(0.875f, object.getConfidence(), 1e-6);
            assertEquals(3.0, object.getYaw(), 1e-9);
            assertEquals(6.25, object.getArea(), 1e-9);
            assertEquals(110.0, object.getBoundingBox().get(1).x, 1e-6);
            assertEquals(List.of(object), result.getTargetsOfClass(5));
            assertTrue(result.getTargetsOfClass(4).isEmpty());
        }
    }

    @Test
    void anObjectsBoundingBoxIsMeasuredFromItsCorners() {
        LumenDetectedObject object = new LumenDetectedObject(2, 0.9f, 0, 0, 1.0, new double[] { 10, 20, 50, 20, 50, 80, 10, 80 }, 0, 0);
        assertEquals(10, object.getBoxX(), 1e-12);
        assertEquals(20, object.getBoxY(), 1e-12);
        assertEquals(40, object.getBoxWidthPixels(), 1e-12);
        assertEquals(60, object.getBoxHeightPixels(), 1e-12);

        LumenDetectedObject noBox = new LumenDetectedObject(2, 0.9f, 0, 0, 1.0, new double[0], 0, 0);
        assertEquals(0, noBox.getBoxWidthPixels());
        assertEquals(0, noBox.getBoxY());
    }

    @Test
    void theNodesKindIsReadFromTheGraph() {
        String graph = "{\"nodes\":[{\"id\":1,\"name\":\"front\",\"table\":\"front-cam\",\"kind\":\"Camera\",\"input\":null},"
                + "{\"id\":2,\"name\":\"front\",\"table\":\"front\",\"kind\":\"ObjectDetectionSink\",\"input\":1}]}";
        try (LumenObjectDetector objects = new LumenObjectDetector(robot, ROOT, "front");
                LumenAprilTagDetector elsewhere = new LumenAprilTagDetector(robot, ROOT, "rear");
                StringPublisher graphPub = coprocessor.getStringTopic("/" + ROOT + "/.graph").publish()) {
            assertTrue(camera.getNodeKind().isEmpty());

            graphPub.set(graph);
            // read as results are read: an AprilTag detector opened on an object detector (warned about), and the object detector itself
            assertTrue(waitFor(() -> {
                camera.getLatestResult();
                objects.getAllUnreadResults();
                elsewhere.getLatestResult();
                return camera.getNodeKind().isPresent() && objects.getNodeKind().isPresent();
            }));
            assertEquals(Optional.of(LumenGraph.OBJECT_DETECTOR), camera.getNodeKind());
            assertEquals(Optional.of(LumenGraph.OBJECT_DETECTOR), objects.getNodeKind());
            // a name the graph does not have (warned about) has no kind
            assertTrue(elsewhere.getNodeKind().isEmpty());
            assertTrue(lumenCoprocessor.getGraph().findByTable("front").orElseThrow().isObjectDetector());
        }
    }

    @Test
    void noResultYetIsAnEmptyResult() {
        LumenAprilTagResult result = camera.getLatestResult();

        assertFalse(result.hasTargets());
        assertEquals(0, result.getSequenceId());
        assertTrue(result.getBestTarget().isEmpty());
        assertTrue(camera.getAllUnreadResults().isEmpty());
    }

    @Test
    void unreadResultsArriveOnceAndInOrder() throws IOException, InterruptedException {
        byte[] packet = golden();
        try (RawPublisher pub = resultPublisher("front")) {
            // values set before the server has acknowledged the new topic are sent as one latest value; a running coprocessor is past that
            Thread.sleep(400);
            long base = NtTime.nowMicros();
            for (long seq = 1; seq <= 3; seq++) pub.set(withSequence(packet, seq), NtTime.toNt(base + seq * 1000));
            coprocessor.flush();

            List<Long> sequences = new ArrayList<>();
            assertTrue(waitFor(() -> {
                camera.getAllUnreadResults().forEach(r -> sequences.add(r.getSequenceId()));
                return sequences.size() >= 3;
            }));
            assertEquals(List.of(1L, 2L, 3L), sequences);
            assertTrue(camera.getAllUnreadResults().isEmpty());
        }
    }

    @Test
    void anUnsupportedSchemaVersionIsIgnored() throws IOException {
        byte[] foreign = golden();
        foreign[1] = 9;
        try (RawPublisher pub = resultPublisher("front")) {
            pub.set(foreign);
            assertTrue(waitFor(() -> robot.isConnected()));
            Thread.sleep(300);

            assertEquals(0, camera.getLatestResult().getSequenceId());
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        }
    }

    @Test
    void cameraNamesMapToSanitisedTables() throws IOException {
        assertEquals("Front_Cam__1", LumenNode.tableName("Front Cam #1"));
        try (LumenAprilTagDetector named = new LumenAprilTagDetector(robot, ROOT, "Front Cam"); RawPublisher pub = resultPublisher("Front_Cam")) {
            pub.set(golden(), NetworkTablesJNI.now());

            assertTrue(waitFor(() -> named.getLatestResult().getSequenceId() == 42));
        }
    }

    @Test
    void enabledSnapshotsAndFpsLimitAreWrittenToTheNode() {
        BooleanSubscriber enabled = coprocessor.getBooleanTopic("/" + ROOT + "/front/config/enabled").subscribe(true);
        IntegerSubscriber snapshot = coprocessor.getIntegerTopic("/" + ROOT + "/front/config/snapshot").subscribe(0);
        IntegerSubscriber fps = coprocessor.getIntegerTopic("/" + ROOT + "/front/config/fpsLimit").subscribe(-99);
        IntegerSubscriber led = coprocessor.getIntegerTopic("/" + ROOT + "/config/ledMode").subscribe(-9);

        camera.setEnabled(false);
        camera.takeSnapshot();
        camera.takeSnapshot();
        camera.setFpsLimit(20);
        lumenCoprocessor.setLed(LumenLedMode.BLINK);

        assertTrue(waitFor(() -> !enabled.get() && snapshot.get() == 2 && fps.get() == 20 && led.get() == 2));
        enabled.close();
        snapshot.close();
        fps.close();
        led.close();
    }

    @Test
    void recordingIsWrittenToTheNodeAndReadBackFromItsStatus() {
        BooleanSubscriber request = coprocessor.getBooleanTopic("/" + ROOT + "/front/config/recording").subscribe(false);
        try (BooleanPublisher status = coprocessor.getBooleanTopic("/" + ROOT + "/front/status/recording").publish()) {
            assertFalse(camera.isRecording());

            camera.startRecording();
            assertTrue(waitFor(request::get));
            status.set(true);
            assertTrue(waitFor(camera::isRecording));

            camera.stopRecording();
            assertTrue(waitFor(() -> !request.get()));
            status.set(false);
            assertTrue(waitFor(() -> !camera.isRecording()));
        }
        request.close();
    }

    @Test
    void theConstrainedSeedAndCameraMountArePublishedAsArrays() {
        DoubleArraySubscriber seed = coprocessor.getDoubleArrayTopic("/" + ROOT + "/front/config/constrainedSeed").subscribe(new double[0]);
        DoubleArraySubscriber mount = coprocessor.getDoubleArrayTopic("/" + ROOT + "/front/config/robotToCamera").subscribe(new double[0]);

        camera.setConstrainedSeed(new Pose2d(3.0, 1.5, Rotation2d.fromRadians(0.3)),
                new Transform3d(new Translation3d(0.3, 0.1, 0.2), new Rotation3d()));

        assertTrue(waitFor(() -> seed.get().length == 3 && mount.get().length == 7));
        assertArrayEquals(new double[] { 3.0, 1.5, 0.3 }, seed.get(), 1e-12);
        assertArrayEquals(new double[] { 0.3, 0.1, 0.2, 1.0, 0.0, 0.0, 0.0 }, mount.get(), 1e-12);
        seed.close();
        mount.close();
    }

    @Test
    void stateIsReadBackFromTheCoprocessorsStatus() {
        try (BooleanPublisher enabled = coprocessor.getBooleanTopic("/" + ROOT + "/front/status/enabled").publish();
                IntegerPublisher fps = coprocessor.getIntegerTopic("/" + ROOT + "/front/status/fpsLimit").publish();
                IntegerPublisher led = coprocessor.getIntegerTopic("/" + ROOT + "/status/ledMode").publish()) {
            assertTrue(camera.isEnabled());
            assertEquals(-1, camera.getFpsLimit());

            enabled.set(false);
            fps.set(15);
            led.set(1);

            assertTrue(waitFor(() -> !camera.isEnabled() && camera.getFpsLimit() == 15 && lumenCoprocessor.getLed() == LumenLedMode.ON));
        }
    }

    @Test
    void theGraphIsReadFromTheCoprocessorAndAnOldProtocolIsRefused() throws IOException {
        String graph = "{\"nodes\":[{\"id\":1,\"name\":\"front\",\"kind\":\"Camera\",\"enabled\":true,\"input\":null},"
                + "{\"id\":2,\"name\":\"front\",\"kind\":\"ApriltagSink\",\"enabled\":false,\"recording\":true,\"input\":1}]}";
        try (StringPublisher graphPub = coprocessor.getStringTopic("/" + ROOT + "/.graph").publish();
                StringPublisher versionPub = coprocessor.getStringTopic("/" + ROOT + "/.version").publish();
                IntegerPublisher protocolPub = coprocessor.getIntegerTopic("/" + ROOT + "/.protocol").publish();
                RawPublisher pub = resultPublisher("front")) {
            graphPub.set(graph);
            assertTrue(waitFor(() -> !lumenCoprocessor.getGraph().getNodes().isEmpty()));
            LumenGraph parsed = lumenCoprocessor.getGraph();
            assertEquals(1, parsed.findCamera("front").orElseThrow().getId());
            assertEquals(List.of(2), parsed.detectorsOf(1).stream().map(LumenGraph.Node::getId).toList());
            assertFalse(parsed.findById(2).orElseThrow().isEnabled());
            assertTrue(parsed.findById(2).orElseThrow().isRecording());
            assertFalse(parsed.findById(1).orElseThrow().isRecording());

            // a coprocessor with another protocol version: its results are ignored
            LumenDetector.setVersionCheckEnabled(true);
            try (LumenAprilTagDetector checked = new LumenAprilTagDetector(robot, ROOT, "front")) {
                versionPub.set("9.9.9");
                protocolPub.set(LumenCoprocessor.PROTOCOL_VERSION + 1);
                pub.set(golden(), NetworkTablesJNI.now());
                assertTrue(waitFor(() -> lumenCoprocessor.getProtocol() == LumenCoprocessor.PROTOCOL_VERSION + 1));
                assertTrue(waitFor(() -> !robot.getEntry("/" + ROOT + "/.version").getString("").isEmpty()));
                assertEquals(0, checked.getLatestResult().getSequenceId());
                assertTrue(checked.getAllUnreadResults().isEmpty());
            } finally {
                LumenDetector.setVersionCheckEnabled(false);
            }
        }
    }

    @Test
    void connectionFollowsTheHeartbeat() throws InterruptedException {
        assertFalse(camera.isConnected());
        try (DoublePublisher heartbeat = coprocessor.getDoubleTopic("/" + ROOT + "/heartbeat").publish()) {
            heartbeat.set(1);
            assertTrue(waitFor(camera::isConnected));

            Thread.sleep(1300); // no further heartbeat
            assertFalse(camera.isConnected());
        }
    }

    @Test
    void intrinsicsAndDistortionAreExposedOnceCalibrated() {
        assertTrue(camera.getCameraMatrix().isEmpty());
        assertTrue(camera.getDistCoeffs().isEmpty());
        try (DoubleArrayPublisher k = coprocessor.getDoubleArrayTopic("/" + ROOT + "/front/cameraIntrinsics").publish();
                DoubleArrayPublisher d = coprocessor.getDoubleArrayTopic("/" + ROOT + "/front/cameraDistortion").publish()) {
            k.set(new double[] {900, 0, 640, 0, 910, 400, 0, 0, 1});
            d.set(new double[] {0.1, -0.2, 0.001, 0.002, 0.03});

            assertTrue(waitFor(() -> camera.getCameraMatrix().isPresent() && camera.getDistCoeffs().isPresent()));
            Matrix<N3, N3> matrix = camera.getCameraMatrix().orElseThrow();
            assertEquals(900, matrix.get(0, 0), 1e-9);
            assertEquals(400, matrix.get(1, 2), 1e-9);
            // the distortion vector always has 8 rows, padded with zeros
            Matrix<N8, N1> dist = camera.getDistCoeffs().orElseThrow();
            assertEquals(-0.2, dist.get(1, 0), 1e-9);
            assertEquals(0.03, dist.get(4, 0), 1e-9);
            assertEquals(0.0, dist.get(7, 0), 1e-9);
        }
    }

    @Test
    void theCoprocessorsVersionIsComparedWithTheLibrarys() {
        assertTrue(lumenCoprocessor.getCoprocessorVersion().isEmpty());
        assertTrue(lumenCoprocessor.getVersionMatch().isEmpty());
        assertTrue(lumenCoprocessor.describeVersions().endsWith("coprocessor not reporting"));
        try (StringPublisher versionPub = coprocessor.getStringTopic("/" + ROOT + "/.version").publish()) {
            versionPub.set(lumenCoprocessor.getLibraryVersion());
            assertTrue(waitFor(() -> lumenCoprocessor.getVersionMatch().isPresent()));
            assertTrue(lumenCoprocessor.getVersionMatch().orElseThrow());
            assertTrue(lumenCoprocessor.describeVersions().endsWith("(match)"));
            versionPub.set("0.0.0-other");
            assertTrue(waitFor(() -> lumenCoprocessor.getVersionMatch().equals(java.util.Optional.of(false))));
            assertEquals("0.0.0-other", lumenCoprocessor.getCoprocessorVersion().orElseThrow());
            assertTrue(lumenCoprocessor.describeVersions().endsWith("(MISMATCH)"));
        }
    }
}
