package frc.robot.subsystems;

import edu.wpi.first.networktables.NetworkTableInstance;
import edu.wpi.first.wpilibj.smartdashboard.SmartDashboard;
import edu.wpi.first.wpilibj2.command.SubsystemBase;
import org.lumenvision.lib.LumenAprilTagDetector;
import java.util.List;
import java.util.Optional;
import java.util.concurrent.CompletableFuture;
import org.lumenvision.lib.LumenCoprocessor;
import org.lumenvision.lib.LumenCoprocessorControl;
import org.lumenvision.lib.LumenGraph;
import org.lumenvision.lib.LumenLedMode;
import org.lumenvision.lib.LumenNode;
import org.lumenvision.lib.LumenObjectDetector;

/**
 * Everything about the coprocessor as a whole, rather than one camera's results: recording the match, the LED, the board's health, the
 * version check, and running only the detectors each match phase needs. {@link VisionSubsystem} is the one that reads tag poses.
 *
 * <p>The names are the nodes' names in the LumenVision web UI. A node the coprocessor doesn't have is reported once as a driver-station
 * warning (nothing is reported in simulation, where there is no coprocessor to ask).
 */
public class CoprocessorSubsystem extends SubsystemBase {
  private static final String kTagDetectorName = "front";
  private static final String kObjectDetectorName = "notes";
  // the address you use in a browser; use the board's IP address if the name does not resolve on the robot network
  private static final String kCoprocessorUrl = "http://lumenvision.local:5800";

  private final LumenCoprocessor m_coprocessor = new LumenCoprocessor(NetworkTableInstance.getDefault());
  private final LumenCoprocessorControl m_control = new LumenCoprocessorControl(kCoprocessorUrl);
  private final LumenAprilTagDetector m_tags = new LumenAprilTagDetector(kTagDetectorName);
  private final LumenObjectDetector m_objects = new LumenObjectDetector(kObjectDetectorName);
  // any node can be controlled by name, not only a detector
  private final LumenNode m_frontCamera =
      new LumenNode(NetworkTableInstance.getDefault(), LumenCoprocessor.DEFAULT_ROOT_TABLE, "front");

  /** Autonomous: record, and look for tags only. */
  public void autonomousStarted() {
    m_coprocessor.startRecording();
    m_tags.setEnabled(true);
    m_objects.setEnabled(false);
  }

  /** Teleop: tags and game pieces. Recording carries on from autonomous. */
  public void teleopStarted() {
    m_coprocessor.startRecording();
    m_tags.setEnabled(true);
    m_objects.setEnabled(true);
  }

  /** Disabled: finish the recording's current segment. */
  public void disabled() {
    m_coprocessor.stopRecording();
  }

  /** Light the vision LED ring (does nothing unless the LED is set up in the web UI's Settings). */
  public void setLed(LumenLedMode mode) {
    m_coprocessor.setLed(mode);
  }

  /** Saves the front camera's latest frame on the coprocessor, for working out afterwards what the robot saw. */
  public void snapshotFrontCamera() {
    m_frontCamera.takeSnapshot();
  }

  /**
   * Makes the named saved graph the one the coprocessor runs (it runs one at a time). Switching takes a few seconds and drops the NetworkTables
   * connection for a moment, so it runs off the robot thread; and nothing happens if that graph is already running. Call it on an event, such
   * as the start of a routine, not from periodic().
   */
  public CompletableFuture<Boolean> useGraph(String name) {
    return CompletableFuture.supplyAsync(() -> m_control.useGraph(name));
  }

  /** The names of the graphs saved on the coprocessor. Blocks briefly (HTTP): call it on an event, not every loop. */
  public List<String> listGraphs() {
    return m_control.listGraphs();
  }

  /** The graph the coprocessor is running, if it knows which. Blocks briefly (HTTP). */
  public Optional<String> getActiveGraph() {
    return m_control.getActiveGraph();
  }

  /** What the coprocessor is running, from its published graph; empty until it has published one. */
  public LumenGraph getGraph() {
    return m_coprocessor.getGraph();
  }

  @Override
  public void periodic() {
    SmartDashboard.putBoolean("Coprocessor/connected", m_tags.isConnected());
    SmartDashboard.putBoolean("Coprocessor/recording", m_coprocessor.isRecording());
    // "lumenlib 1.2.0, coprocessor 1.2.0 (match)", or MISMATCH, or "coprocessor not reporting"
    SmartDashboard.putString("Coprocessor/versions", m_coprocessor.describeVersions());
    SmartDashboard.putBoolean("Coprocessor/versionOk", m_coprocessor.getVersionMatch().orElse(true));

    // empty until the first status arrives; a throttling board is the usual reason detection slows down
    m_coprocessor
        .getBoardStatus()
        .ifPresent(
            status -> {
              SmartDashboard.putNumber("Coprocessor/tempC", status.getMaxTemperatureCelsius());
              SmartDashboard.putNumber("Coprocessor/cpuPercent", status.getCpuUsagePercent());
              SmartDashboard.putNumber("Coprocessor/ramPercent", status.getRamUsagePercent());
              SmartDashboard.putBoolean("Coprocessor/throttled", status.isThrottled());
            });
  }
}
