package org.lumenvision.photoncompat.sim;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertInstanceOf;

import edu.wpi.first.math.geometry.Pose3d;
import edu.wpi.first.math.geometry.Transform3d;
import edu.wpi.first.networktables.NetworkTableInstance;
import java.util.List;
import org.junit.jupiter.api.Test;
import org.lumenvision.lib.LumenDetector;
import org.lumenvision.lib.sim.LumenCameraSim;
import org.lumenvision.lib.sim.LumenSim;
import org.lumenvision.photoncompat.PhotonCamera;

// The PhotonLib names are thin subclasses of the native simulation, so code written against them keeps compiling and running.
class PhotonCompatSimNamesTest {
    @Test
    void thePhotonLibNamesAreTheNativeSimulation() {
        NetworkTableInstance nt = NetworkTableInstance.create();
        LumenDetector.setVersionCheckEnabled(false);
        try (PhotonCamera camera = new PhotonCamera(nt, "lumenvision", "front")) {
            SimCameraProperties properties = SimCameraProperties.OV9281_1280_800().setFPS(30); // chains keep the PhotonLib type
            try (PhotonCameraSim cameraSim = new PhotonCameraSim(camera, properties)) {
                VisionSystemSim system = new VisionSystemSim("main");
                system.addCamera(cameraSim, new Transform3d());
                system.addVisionTargets(new VisionTargetSim(new Pose3d(), TargetModel.kAprilTag36h11, 3));
                assertInstanceOf(LumenSim.class, system);
                assertInstanceOf(LumenCameraSim.class, cameraSim);
                assertEquals(1280, cameraSim.getProperties().getResWidth());
                assertEquals(1, system.getCameraSims().size());
                assertEquals(List.of(3), system.getVisionTargets().stream().map(t -> t.getFiducialId()).toList());
            }
        } finally {
            nt.close();
        }
    }
}
