package org.lumenvision.photoncompat.sim;

import org.lumenvision.lib.LumenDetector;
import org.lumenvision.lib.sim.LumenCameraProperties;
import org.lumenvision.lib.sim.LumenCameraSim;
import org.lumenvision.photoncompat.PhotonCamera;

/** PhotonLib's name for {@link LumenCameraSim}, kept so a team migrating from PhotonLib changes only its imports. */
public class PhotonCameraSim extends LumenCameraSim {
    public PhotonCameraSim(LumenDetector<?> camera, LumenCameraProperties properties) {
        super(camera, properties);
    }

    public PhotonCameraSim(PhotonCamera camera, LumenCameraProperties properties) {
        super(camera.getLumenDetector(), properties);
    }
}
