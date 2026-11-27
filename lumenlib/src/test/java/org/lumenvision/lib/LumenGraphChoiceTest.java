package org.lumenvision.lib;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertTrue;

import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;
import java.io.IOException;
import java.net.InetSocketAddress;
import java.net.URLDecoder;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.Optional;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;

// Listing and choosing the coprocessor's saved graphs, against a stand-in for GraphProfileController's three routes.
class LumenGraphChoiceTest {
    private HttpServer server;
    private final List<String> saved = List.of("auto-tags", "teleop-notes", "Week 0 match");
    private final List<String> activations = new ArrayList<>();
    private volatile String active = "";

    @BeforeEach
    void start() throws IOException {
        server = HttpServer.create(new InetSocketAddress("127.0.0.1", 0), 0);
        // GraphProfileController.List: a JSON array of names
        server.createContext("/api/graphProfile/list", exchange -> {
            StringBuilder json = new StringBuilder("[");
            for (int i = 0; i < saved.size(); i++) json.append(i == 0 ? "" : ",").append('"').append(saved.get(i)).append('"');
            reply(exchange, 200, json.append(']').toString());
        });
        // GraphProfileController.Active: a JSON string, empty when none
        server.createContext("/api/graphProfile/active", exchange -> reply(exchange, 200, "\"" + active + "\""));
        // GraphProfileController.Activate: 200 for a saved profile, 500 (FileNotFoundException) for any other
        server.createContext("/api/graphProfile/activate", exchange -> {
            String query = exchange.getRequestURI().getRawQuery();
            String name = URLDecoder.decode(query.substring("name=".length()), StandardCharsets.UTF_8);
            if (!"POST".equals(exchange.getRequestMethod()) || !saved.contains(name)) {
                reply(exchange, 500, "");
                return;
            }
            activations.add(name);
            active = name;
            reply(exchange, 200, "");
        });
        server.start();
    }

    @AfterEach
    void stop() {
        server.stop(0);
    }

    private static void reply(HttpExchange exchange, int status, String body) throws IOException {
        byte[] bytes = body.getBytes(StandardCharsets.UTF_8);
        exchange.getResponseHeaders().add("Content-Type", "application/json; charset=utf-8");
        exchange.sendResponseHeaders(status, bytes.length == 0 ? -1 : bytes.length);
        if (bytes.length > 0) exchange.getResponseBody().write(bytes);
        exchange.close();
    }

    private LumenCoprocessorControl control() {
        return new LumenCoprocessorControl("http://127.0.0.1:" + server.getAddress().getPort());
    }

    @Test
    void theSavedGraphsAreListed() {
        assertEquals(saved, control().listGraphs());
    }

    @Test
    void theActiveGraphIsEmptyUntilOneIsChosen() {
        assertEquals(Optional.empty(), control().getActiveGraph());
        assertTrue(control().activateGraph("auto-tags"));
        assertEquals(Optional.of("auto-tags"), control().getActiveGraph());
    }

    @Test
    void aNameWithSpacesReachesTheCoprocessorWhole() {
        assertTrue(control().activateGraph("Week 0 match"));
        assertEquals(List.of("Week 0 match"), activations);
    }

    @Test
    void anUnknownGraphIsNotActivated() {
        assertFalse(control().activateGraph("no-such-graph"));
        assertTrue(activations.isEmpty());
        assertEquals(Optional.empty(), control().getActiveGraph());
    }

    @Test
    void useGraphSwitchesOnlyWhenTheGraphIsNotAlreadyRunning() {
        LumenCoprocessorControl control = control();
        assertTrue(control.useGraph("auto-tags"));
        assertTrue(control.useGraph("auto-tags")); // already running: nothing is restarted
        assertEquals(List.of("auto-tags"), activations);
        assertTrue(control.useGraph("teleop-notes"));
        assertEquals(List.of("auto-tags", "teleop-notes"), activations);
        assertFalse(control.useGraph("no-such-graph"));
        assertEquals(Optional.of("teleop-notes"), control.getActiveGraph()); // a failed switch leaves the running graph alone
    }

    @Test
    void anUnreachableCoprocessorGivesEmptyAnswersAndNeverThrows() {
        LumenCoprocessorControl gone = new LumenCoprocessorControl("http://127.0.0.1:1");
        assertTrue(gone.listGraphs().isEmpty());
        assertEquals(Optional.empty(), gone.getActiveGraph());
        assertFalse(gone.activateGraph("auto-tags"));
        assertFalse(gone.useGraph("auto-tags"));
    }
}
