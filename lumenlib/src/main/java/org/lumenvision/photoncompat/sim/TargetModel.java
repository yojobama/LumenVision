package org.lumenvision.photoncompat.sim;

import edu.wpi.first.math.geometry.Translation3d;
import edu.wpi.first.math.util.Units;
import java.util.List;
import org.lumenvision.lib.sim.LumenTargetModel;

/** PhotonLib's name for {@link LumenTargetModel}, kept so a team migrating from PhotonLib changes only its imports. */
public class TargetModel extends LumenTargetModel {
    /** A 6.5 inch 36h11 tag, the size used on the FRC field since 2024. */
    public static final TargetModel kAprilTag36h11 = new TargetModel(Units.inchesToMeters(6.5), Units.inchesToMeters(6.5));
    /** A 6 inch 16h5 tag. */
    public static final TargetModel kAprilTag16h5 = new TargetModel(Units.inchesToMeters(6.0), Units.inchesToMeters(6.0));

    public TargetModel(double widthMeters, double heightMeters) {
        super(widthMeters, heightMeters);
    }

    public TargetModel(List<Translation3d> vertices) {
        super(vertices);
    }

    public static TargetModel cuboid(double lengthMeters, double widthMeters, double heightMeters) {
        return new TargetModel(LumenTargetModel.cuboid(lengthMeters, widthMeters, heightMeters).getVertices());
    }
}
