package org.lumenvision.lib;

import static org.junit.jupiter.api.Assumptions.assumeTrue;

import org.wpilib.networktables.NetworkTableInstance;
import org.junit.jupiter.api.Test;

// Diagnostic for the hardware setup: lists which camera topics exist every few seconds. Run with -Dlumen.hil.watch=<seconds>.
class LumenHardwareWatch {
    @Test
    void watchTopics() throws Exception {
        assumeTrue(System.getProperty("lumen.hil.watch") != null, "set -Dlumen.hil.watch=<seconds>");
        int seconds = Integer.parseInt(System.getProperty("lumen.hil.watch"));
        NetworkTableInstance server = NetworkTableInstance.create();
        server.startServer("", "0.0.0.0", "", 5810);
        // topics are only announced to a client that subscribes to them
        org.wpilib.networktables.MultiSubscriber all = new org.wpilib.networktables.MultiSubscriber(server, new String[] {"/lumenvision/"});
        try {
            for (int t = 0; t < seconds; t += 3) {
                StringBuilder topics = new StringBuilder();
                int nodeTopics = 0;
                for (org.wpilib.networktables.TopicInfo info : server.getTopicInfo()) {
                    if (!info.name.contains("/config/")) topics.append(info.name.replace("/lumenvision/", "")).append(' ');
                    if (info.name.contains("/front/") && !info.name.contains("/config/")) nodeTopics++;
                }
                System.out.println("WATCH t=" + t + " clients=" + server.getConnections().length + " nodeTopics=" + nodeTopics + " : " + topics);
                Thread.sleep(3000);
            }
        } finally {
            all.close();
            server.stopServer();
            server.close();
        }
    }
}
