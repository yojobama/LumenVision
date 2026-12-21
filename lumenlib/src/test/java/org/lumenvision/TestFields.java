package org.lumenvision;

import java.util.List;
import org.lumenvision.TestFields;
import org.wpilib.fields.Field;
import org.wpilib.fields.FieldTag;

/** Builds the small tag layouts the tests use (WPILib 2027's Field has no (tags, length, width) constructor). */
public final class TestFields {
    private TestFields() {}

    public static Field layout(List<FieldTag> tags, double length, double width) {
        return new Field("test", "2026", "test", null, length, width, "frc", tags);
    }
}
