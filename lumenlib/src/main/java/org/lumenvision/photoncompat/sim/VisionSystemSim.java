package org.lumenvision.photoncompat.sim;

import org.lumenvision.lib.sim.LumenSim;

/** PhotonLib's name for {@link LumenSim}, kept so a team migrating from PhotonLib changes only its imports. */
public class VisionSystemSim extends LumenSim {
    public VisionSystemSim(String visionSystemName) {
        super(visionSystemName);
    }
}
