package org.lumenvision.lib;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import java.io.IOException;
import java.net.URI;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.time.Duration;
import java.util.ArrayList;
import java.util.List;
import java.util.Optional;

/**
 * REST-based control of a LumenVision coprocessor: saving snapshots to a file on it, and choosing which saved graph it runs.
 * Each call is a blocking HTTP request, so call it from event-driven code, not a periodic loop. For
 * match recording use {@link LumenCoprocessor}.
 */
public class LumenCoprocessorControl {
    private final HttpClient client = HttpClient.newBuilder().connectTimeout(Duration.ofSeconds(2)).build();
    private final String baseUrl;

    /**
     * @param baseUrl the coprocessor's web address, e.g. {@code http://lumenvision.local:5800}, with no
     *     trailing slash or {@code /api} suffix
     */
    public LumenCoprocessorControl(String baseUrl) {
        this.baseUrl = baseUrl;
    }

    // every REST route lives under /api
    private URI api(String path) {
        return URI.create(baseUrl + "/api" + path);
    }

    /**
     * Saves a source's latest frame to a file on the coprocessor (not transferred to the robot).
     *
     * @param sourceId the coprocessor-side source id
     * @param fileName a bare file name, e.g. {@code "match17-auto.png"}; it is resolved under the
     *     coprocessor's snapshots directory
     * @return true if the coprocessor reports it saved successfully
     */
    public boolean saveSnapshot(int sourceId, String fileName) {
        // encoded: a space, '#' or '&' in an event-named file would otherwise throw or cut the name short
        String body = send("/source/snapshot?SourceID=" + sourceId + "&fileName=" + URLEncoder.encode(fileName, StandardCharsets.UTF_8), "POST");
        // the coprocessor answers 200 with "false" when it had no frame to save or the write failed
        return body != null && Boolean.parseBoolean(body.trim());
    }

    // ---- graphs ----
    //
    // A "graph" is a saved set of cameras and detectors (what the web UI calls a graph profile). The coprocessor runs exactly one at a time:
    // choosing another stops every camera and detector of the current one and starts the new one's, which takes a few seconds, and the
    // robot's NetworkTables connection to the coprocessor drops and returns meanwhile. So choose a graph in an event (an auto routine
    // starting, a button), never from a periodic loop, and prefer useGraph, which does nothing when that graph is already running.

    private static final ObjectMapper MAPPER = new ObjectMapper();

    // switching tears the whole graph down and rebuilds it, so it gets much longer than a snapshot does
    private static final Duration ACTIVATE_TIMEOUT = Duration.ofSeconds(30);

    /**
     * The names of the graphs saved on the coprocessor, in alphabetical order. Empty when there are none, or when the coprocessor cannot
     * be reached (this never throws; check {@code isEmpty()} knowing it covers both).
     */
    public List<String> listGraphs() {
        String body = send("/graphProfile/list", "GET", Duration.ofSeconds(2));
        List<String> names = new ArrayList<>();
        if (body == null) return names;
        try {
            JsonNode array = MAPPER.readTree(body);
            if (array.isArray()) for (JsonNode name : array) if (name.isTextual()) names.add(name.asText());
        } catch (IOException e) {
            names.clear();
        }
        return names;
    }

    /**
     * The graph the coprocessor is running: the last one chosen with {@link #activateGraph} or saved from the web UI. Empty when none was
     * ever chosen, or when the coprocessor cannot be reached. Edits made in the web UI after choosing it are not tracked.
     */
    public Optional<String> getActiveGraph() {
        String body = send("/graphProfile/active", "GET", Duration.ofSeconds(2));
        if (body == null) return Optional.empty();
        try {
            JsonNode name = MAPPER.readTree(body);
            return name != null && name.isTextual() && !name.asText().isEmpty() ? Optional.of(name.asText()) : Optional.empty();
        } catch (IOException e) {
            return Optional.empty();
        }
    }

    /**
     * Switches the coprocessor to the named graph, replacing the one it is running. Blocks until it has been rebuilt (up to 30 seconds).
     * This restarts every camera and detector even when the graph is already the active one; see {@link #useGraph} to avoid that.
     *
     * @param name one of {@link #listGraphs()}
     * @return true if the coprocessor switched; false if there is no such graph or the coprocessor could not be reached
     */
    public boolean activateGraph(String name) {
        return send("/graphProfile/activate?name=" + URLEncoder.encode(name, StandardCharsets.UTF_8), "POST", ACTIVATE_TIMEOUT) != null;
    }

    /**
     * Makes sure the named graph is the one running: nothing happens (and nothing restarts) when it already is, otherwise it is switched
     * to as {@link #activateGraph} does.
     *
     * @return true if the named graph is running when this returns
     */
    public boolean useGraph(String name) {
        if (getActiveGraph().filter(name::equals).isPresent()) return true;
        return activateGraph(name);
    }

    private boolean sendPatch(String path) {
        return sendNoBody(path, "PATCH");
    }

    private boolean sendPost(String path) {
        return sendNoBody(path, "POST");
    }

    private boolean sendNoBody(String path, String method) {
        return send(path, method) != null;
    }

    // the response body of a 2xx answer, or null when the request failed or was refused
    private String send(String path, String method) {
        return send(path, method, Duration.ofSeconds(2));
    }

    private String send(String path, String method, Duration timeout) {
        try {
            HttpRequest request =
                    HttpRequest.newBuilder(api(path))
                            .method(method, HttpRequest.BodyPublishers.noBody())
                            .timeout(timeout)
                            .build();
            HttpResponse<String> response = client.send(request, HttpResponse.BodyHandlers.ofString());
            return response.statusCode() >= 200 && response.statusCode() < 300 ? response.body() : null;
        } catch (IOException | InterruptedException | IllegalArgumentException e) {
            if (e instanceof InterruptedException) Thread.currentThread().interrupt();
            return null;
        }
    }
}
