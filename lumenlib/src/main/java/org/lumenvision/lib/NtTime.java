package org.lumenvision.lib;

import org.wpilib.networktables.NetworkTablesJNI;

/**
 * NetworkTables time, converted to the microseconds this library's API uses. WPILib 2026 and earlier reported NT timestamps in microseconds;
 * 2027 reports nanoseconds (the NT4 wire format is unchanged), so every timestamp that comes out of or goes into ntcore passes through here.
 * Internal to lumenlib.
 */
public final class NtTime {
    private NtTime() {}

    /** The NT clock now, in microseconds. */
    public static long nowMicros() {
        return toMicros(NetworkTablesJNI.now());
    }

    /** A timestamp as ntcore reports it (nanoseconds), in microseconds. */
    public static long toMicros(long ntTimestamp) {
        return ntTimestamp / 1000;
    }

    /** Microseconds on the NT clock, as ntcore takes a timestamp when publishing. */
    public static long toNt(long micros) {
        return micros * 1000;
    }
}
