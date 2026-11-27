package org.lumenvision.photoncompat.sim;

import edu.wpi.first.math.geometry.Pose3d;
import org.lumenvision.lib.sim.LumenSimTarget;
import org.lumenvision.lib.sim.LumenTargetModel;

/** PhotonLib's name for {@link LumenSimTarget}, kept so a team migrating from PhotonLib changes only its imports. */
public class VisionTargetSim extends LumenSimTarget {
    public VisionTargetSim(Pose3d pose, LumenTargetModel model) {
        super(pose, model);
    }

    public VisionTargetSim(Pose3d pose, LumenTargetModel model, int fiducialId) {
        super(pose, model, fiducialId);
    }
}
