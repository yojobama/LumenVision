package org.lumenvision.lib;

import static org.junit.jupiter.api.Assertions.assertTrue;
import static org.junit.jupiter.api.Assumptions.assumeTrue;

import edu.wpi.first.apriltag.AprilTagFieldLayout;
import edu.wpi.first.math.geometry.Pose3d;
import edu.wpi.first.math.geometry.Transform3d;
import edu.wpi.first.networktables.NetworkTableInstance;
import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Optional;
import org.junit.jupiter.api.Tag;
import org.junit.jupiter.api.Test;

/**
 * Plays the robot against a real LumenVision server that is playing a rendered field video (tools/simcam/render_field.py), and checks the
 * multi-tag camera pose the coprocessor publishes against the pose the video was rendered from.
 *
 * Opt in with -Dlumen.simfield.csv=<ground truth csv> (and -Dlumen.simfield.layout=<field layout json>). This JVM is the NT4 server, as on a
 * robot; point the coprocessor's NetworkTables sink at this machine's port (default 5810). The video loops, so each estimate is matched to
 * the nearest ground-truth pose, which bounds the error from below by the spacing of the path's samples.
 */
@Tag("sim")
class LumenSimFieldTest {
    private record Truth(double x, double y, double z, double yawDeg) {}

    private static List<Truth> readTruth(Path csv) throws IOException {
        List<Truth> out = new ArrayList<>();
        List<String> lines = Files.readAllLines(csv);
        for (String line : lines.subList(1, lines.size())) {
            String[] c = line.split(",");
            out.add(new Truth(Double.parseDouble(c[2]), Double.parseDouble(c[3]), Double.parseDouble(c[4]), Double.parseDouble(c[5])));
        }
        return out;
    }

    private static double angleDiff(double a, double b) {
        double d = (a - b) % 360;
        if (d > 180) d -= 360;
        if (d < -180) d += 360;
        return Math.abs(d);
    }

    private static double percentile(List<Double> sorted, double p) {
        return sorted.get(Math.min(sorted.size() - 1, (int) Math.floor(p * sorted.size())));
    }

    @Test
    void multiTagPoseMatchesTheRenderedPath() throws Exception {
        String csv = System.getProperty("lumen.simfield.csv");
        assumeTrue(csv != null, "set -Dlumen.simfield.csv to run against a live coprocessor");
        double seconds = Double.parseDouble(System.getProperty("lumen.simfield.seconds", "30"));
        int port = Integer.parseInt(System.getProperty("lumen.simfield.port", "5810"));
        List<Truth> truth = readTruth(Paths.get(csv));

        NetworkTableInstance robot = NetworkTableInstance.create();
        robot.startServer("", "0.0.0.0", 5811, port);
        List<Double> posErr = new ArrayList<>();
        List<Double> yawErr = new ArrayList<>();
        int results = 0, withTags = 0, withPose = 0;
        long sequenceGaps = 0, lastSequence = -1;
        try (LumenAprilTagDetector front = new LumenAprilTagDetector(robot, "lumenvision", "front")) {
            long waitUntil = System.currentTimeMillis() + 60_000;
            while (!robot.isConnected() && System.currentTimeMillis() < waitUntil) Thread.sleep(100);
            assertTrue(robot.isConnected(), "no coprocessor connected to this NetworkTables server on port " + port);
            System.out.println("SIMFIELD coprocessor connected");

            long end = System.currentTimeMillis() + (long) (seconds * 1000);
            while (System.currentTimeMillis() < end) {
                for (LumenAprilTagResult result : front.getAllUnreadResults()) {
                    results++;
                    if (lastSequence >= 0 && result.getSequenceId() > lastSequence + 1) sequenceGaps += result.getSequenceId() - lastSequence - 1;
                    lastSequence = result.getSequenceId();
                    if (!result.getTargets().isEmpty()) withTags++;
                    Optional<LumenMultiTagResult> multi = result.getMultiTagResult();
                    if (multi.isEmpty()) continue;
                    withPose++;
                    // identity mount: the "robot" is the camera, in the field frame (x forward, y left, z up)
                    Pose3d pose = multi.get().getFieldToCamera();
                    double yaw = Math.toDegrees(pose.getRotation().getZ());
                    double best = Double.MAX_VALUE, bestYaw = 0;
                    for (Truth t : truth) {
                        double d = Math.sqrt(Math.pow(t.x - pose.getX(), 2) + Math.pow(t.y - pose.getY(), 2) + Math.pow(t.z - pose.getZ(), 2));
                        if (d < best) { best = d; bestYaw = angleDiff(t.yawDeg, yaw); }
                    }
                    posErr.add(best);
                    yawErr.add(bestYaw);
                }
                Thread.sleep(5);
            }
            if (results == 0) {
                // say what the coprocessor did publish, to tell "nothing connected" from "connected but no results"
                for (var topic : robot.getTopics("/lumenvision/")) System.out.println("SIMFIELD topic " + topic.getName() + " (" + topic.getTypeString() + ")");
                double beat = robot.getEntry("/lumenvision/heartbeat").getDouble(-1);
                Thread.sleep(1000);
                System.out.println("SIMFIELD heartbeat " + beat + " -> " + robot.getEntry("/lumenvision/heartbeat").getDouble(-1)
                        + " (it only advances when the sink processes a result)");
                System.out.println("SIMFIELD .status=" + robot.getEntry("/lumenvision/.status").getString("?"));
                System.out.println("SIMFIELD .version=" + robot.getEntry("/lumenvision/.version").getString("?")
                        + " .protocol=" + robot.getEntry("/lumenvision/.protocol").getInteger(-1));
            }
        } finally {
            robot.stopServer();
            robot.close();
        }

        Collections.sort(posErr);
        Collections.sort(yawErr);
        System.out.printf("SIMFIELD results=%d withTags=%d withMultiTagPose=%d sequenceGaps=%d%n", results, withTags, withPose, sequenceGaps);
        if (!posErr.isEmpty()) {
            System.out.printf("SIMFIELD position error to nearest rendered pose (m): median=%.4f p95=%.4f max=%.4f%n",
                    percentile(posErr, 0.5), percentile(posErr, 0.95), posErr.get(posErr.size() - 1));
            System.out.printf("SIMFIELD yaw error (deg): median=%.3f p95=%.3f max=%.3f%n",
                    percentile(yawErr, 0.5), percentile(yawErr, 0.95), yawErr.get(yawErr.size() - 1));
        }
        assertTrue(results > 0, "the coprocessor published no results");
        assertTrue(withPose > 0, "no multi-tag pose was published (is the sink's field layout and calibration set?)");
        assertTrue(percentile(posErr, 0.95) < 0.15, "95th percentile position error above 15 cm");
    }
}
