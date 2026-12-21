#pragma once
#ifdef LUMEN_WITH_NT4

#include "ISink.h"
#include <wpi/nt/NetworkTableInstance.hpp>
#include <wpi/nt/BooleanTopic.hpp>
#include <wpi/nt/IntegerTopic.hpp>
#include <wpi/nt/RawTopic.hpp>
#include <mutex>
#include <optional>
#include <string>
#include <unordered_map>
#include <vector>

class SystemMonitor;

// Version of the robot-facing topic layout, published as "<rootTable>/.protocol" so a vendordep can refuse a coprocessor it cannot talk to.
inline constexpr int kNetworkTablesProtocol = 4;

struct NetworkTablesConfig {
	// exactly one of these should be set; teamNumber takes precedence if both are
	std::optional<unsigned int> teamNumber;
	std::string serverAddress; // used when teamNumber is not set
	unsigned int port = 0;     // 0 = NT4 default port
	std::string clientIdentity = "lumenvision";
	std::string rootTable = "lumenvision";
};

// One bound source's rolling stream stats, tracked across Process() calls to derive fps.
struct NetworkTablesStreamStats {
	uint64_t lastFrameNumber = 0;
	uint64_t lastCaptureTimeUs = 0;
	// last NT timestamp a frame's topics were written with; keeps them monotonic
	int64_t lastNtCaptureNs = 0; // ntcore timestamps are nanoseconds (WPILib 2027)
	// when this sink last published the source's result (SourceResult::NowUs); ".status" nodeCount counts the recent ones
	uint64_t lastPublishedUs = 0;
	double fps = 0.0;
};

// Terminal sink (not an ISource): publishes every bound source's latest JSON result to an NT4 server,
// one subtable per source id.
class NetworkTablesSink : public ISink
{
public:
	// Non-owning pointer to Manager's shared SystemMonitor; must outlive this sink.
	// May be null, in which case ".status" omits the board fields (see PublishStatus).
	NetworkTablesSink(std::shared_ptr<Logger> logger, std::string id, NetworkTablesConfig config,
		SystemMonitor* systemMonitor = nullptr);
	~NetworkTablesSink();

	bool IsConnected() const;
	// small JSON status blob (connected, server, identity, latency)
	std::string GetConnectionStatus() const;

	// Drains "<sourceId>/config/fpsLimit", ".../enabled", ".../recording" and ".../snapshot" writes since the last call as a JSON array of
	// {"sourceId", "fpsLimit"?, "enabled"?, "recording"?, "snapshots"?,
	// "constrainedSeed"? ([x, y, yaw]), "robotToCamera"? ([x, y, z, qw, qx, qy, qz])};
	// the snapshot fields count the writes seen (each write is one request, whatever its value); each request is returned once.
	std::string PollConfigRequests();

	// Drains the coprocessor-wide robot-writable "<rootTable>/config/ledMode": -2 if unwritten since the last call, else the written
	// value (-1 default, 0 off, 1 on, 2 blink).
	int PollLedRequest();
	// Publishes "<rootTable>/status/ledMode": the LED mode actually applied.
	void SetLedStatus(int mode);
	// Publishes "<rootTable>/<node>/status/fpsLimit": the setting actually in effect, so robot code can read
	// them back without a separate request.
	void PublishNodeStatus(const std::string& nodeId, int fpsLimit);
	// Publishes "<rootTable>/<node>/status/enabled": whether the node is running.
	void PublishNodeEnabled(const std::string& nodeId, bool enabled);
	// Publishes "<rootTable>/<node>/status/recording": whether a RecordSink is running on the node.
	void PublishNodeRecording(const std::string& nodeId, bool recording);

	// The graph description republished as "<rootTable>/.graph" on every tick, so robot code can find nodes by name.
	void SetGraphJson(const std::string& json);

	// Drains the coprocessor-wide "<rootTable>/config/recording" boolean: -1 if unwritten since the last
	// call, else 0/1. Desired state, not a toggle.
	int PollRecordingRequest();

	// Publishes "<rootTable>/status/recording": whether the coprocessor is actually recording.
	void SetRecordingStatus(bool recording);

	// Publishes a node's topics under this table name instead of its id (and maps robot config writes on that name back to the
	// id), so robot code can address a camera by name. The name is sanitised to [A-Za-z0-9_.-]; an empty alias clears it.
	void SetNodeAlias(const std::string& nodeId, const std::string& alias);

private:
	// wpi::nt::Event callback for every topic under this sink's root table; parses the source id and
	// per-node config writes out of the topic name.
	void OnConfigValueChanged(const wpi::nt::Event& event);
	void Process(const std::vector<SourceResult>& results) override;
	// publishes ".status" every kStatusIntervalUs, whether or not any node is producing results
	void OnPoll() override;
	// "<rootTable>/.status", a JSON object: uptimeSeconds (this sink's), nodeCount (nodes whose results it published in the last second),
	// serverTimeOffsetUs (null until NT has synchronised the clocks), and from the SystemMonitor: cpuUsagePercent, cpuTemperatureC (null when
	// unreadable), temperaturesC ({zone type: degrees}), throttled, ramUsedMB, ramTotalMB, diskUsedPercent, diskFreeMB, boardUptimeSeconds.
	// Read by lumenlib's LumenCoprocessor.getBoardStatus().
	void PublishStatus();
	static constexpr uint64_t kStatusIntervalUs = 200'000;
	uint64_t m_LastStatusUs = 0;

	// Writes one source's JSON to its NT subtable: legacy parallel arrays, flattened best-target scalars and
	// the binary "result" packet (see BuildResultPacket). Non-AprilTag JSON falls back to a "raw" string topic.
	void PublishSourceResult(const SourceResult& result);

	std::string TableNameForNode(const std::string& nodeId) const;
	std::string NodeIdForTableName(const std::string& tableName) const;

	wpi::nt::NetworkTableInstance m_Instance;
	NetworkTablesConfig m_Config;
	std::shared_ptr<Logger> m_Logger;
	SystemMonitor* m_SystemMonitor;
	uint64_t m_Heartbeat = 0;
	uint64_t m_ConstructedAtUs = 0;
	std::unordered_map<std::string, NetworkTablesStreamStats> m_StreamStats;

	mutable std::mutex m_AliasMutex;
	std::unordered_map<std::string, std::string> m_NodeAliases; // node id -> table name
	std::unordered_map<std::string, std::string> m_AliasToNode; // table name -> node id

	NT_Listener m_ConfigListener = 0;
	std::mutex m_ConfigMutex;
	struct PendingConfigRequest {
		std::optional<int> fpsLimit;
		std::optional<bool> enabled;
		std::optional<bool> recording;
		int snapshots = 0;
		std::optional<std::vector<double>> constrainedSeed;   // [x, y, yaw]
		std::optional<std::vector<double>> robotToCamera;     // [x, y, z, qw, qx, qy, qz]
	};
	// guarded by m_ConfigMutex; OnConfigValueChanged runs on ntcore's listener thread
	std::unordered_map<std::string, PendingConfigRequest> m_PendingConfig;
	std::optional<bool> m_PendingRecording; // guarded by m_ConfigMutex too
	std::optional<int> m_PendingLed;        // guarded by m_ConfigMutex too
	std::string m_GraphJson;                // guarded by m_ConfigMutex too

	// one per camera topic; "send all" so a robot reading its queue sees every frame rather than only the latest per send period
	std::unordered_map<std::string, wpi::nt::RawPublisher> m_ResultPublishers;

	wpi::nt::BooleanPublisher m_RecordingStatusPublisher;
	wpi::nt::IntegerPublisher m_LedStatusPublisher;
};

#endif // LUMEN_WITH_NT4
