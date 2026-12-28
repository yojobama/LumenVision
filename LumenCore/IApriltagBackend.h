#pragma once
#include <apriltag/apriltag.h>
#include <opencv2/opencv.hpp>
#include <string>
#include <utility>
#include <vector>

// Plain (unscoped) enum: SWIG wraps a scoped enum as an opaque handle (as with YoloVariant). Kept here so the CPU
// backend needn't include the Vulkan one.
enum ApriltagBackendKind {
	APRILTAG_BACKEND_CPU,
	APRILTAG_BACKEND_VULKAN
};

// Edge-refinement implementation. Plain (unscoped) enum for SWIG, as above. Only the first four were selectable with vkapriltag 1.x; vkapriltag 2.0 removed
// the fast, ultrafast and upstream methods and runs one profile-fit refinement whatever is requested, so the Vulkan backend ignores the request and
// reports REFINE_PROFILE (GetRefineModeSupported() is false). The values stay so that saved graphs, the REST API and the UI keep working. The CPU
// backend always runs upstream's refine_edges.
//   REFINE_UPSTREAM  upstream's compiled refine_edges() (the reference)
//   REFINE_EXACT     upstream's arithmetic without libm modf(); bit-identical to REFINE_UPSTREAM
//   REFINE_FAST      single-precision inner loop; not bit-identical
//   REFINE_ULTRAFAST as REFINE_FAST, and only quads that already decode unrefined are refined
//   REFINE_PROFILE   vkapriltag 2.0's profile fit (the only refinement the Vulkan backend has)
enum RefineEdgesMode {
	REFINE_UPSTREAM,
	REFINE_EXACT,
	REFINE_FAST,
	REFINE_ULTRAFAST,
	REFINE_PROFILE
};

// Tag family (plain enum for SWIG). Both backends decode any of these; the Vulkan GPU pass reads the tag size and border polarity from the family.
enum ApriltagFamilyKind {
	APRILTAG_FAMILY_36H11,
	APRILTAG_FAMILY_16H5,
	APRILTAG_FAMILY_25H9,
	APRILTAG_FAMILY_STANDARD41H12
};

// How the Vulkan detector processes frames (plain enum for SWIG). PIPELINED returns each frame's tags pipelineDepth frames later, while the GPU works
// on the next one (higher rate, later result); TRACKING follows the tags of earlier frames and skips most of the GPU work on slow scenes.
enum ApriltagModeKind {
	APRILTAG_MODE_SYNC,
	APRILTAG_MODE_PIPELINED,
	APRILTAG_MODE_TRACKING
};

// One level of a multi-level search: the frame is searched at `decimation` (averaging blocks when `box`, else taking one pixel of each) for tags
// whose side is between minPixels and maxPixels in the full-resolution picture (0: no limit).
struct ApriltagLevel {
	int decimation = 1;
	bool box = false;
	int minPixels = 0;
	int maxPixels = 0;
};

// Parses ApriltagTuning::levels, "D[b][:min-max]" entries separated by ';' (for example "1:0-40;4b:40-0"), into `out`. An empty string is no
// levels. False (and `out` empty) when the text is malformed: more than 4 entries, a decimation outside 1..8, or max below min.
inline bool ParseApriltagLevels(const std::string& text, std::vector<ApriltagLevel>& out)
{
	out.clear();
	size_t at = 0;
	auto number = [&](int& value) {
		const size_t start = at;
		value = 0;
		while (at < text.size() && text[at] >= '0' && text[at] <= '9' && at - start < 6) value = value * 10 + (text[at++] - '0');
		return at > start;
	};
	auto take = [&](char c) { if (at < text.size() && text[at] == c) { at++; return true; } return false; };
	while (at < text.size()) {
		ApriltagLevel level;
		bool ok = number(level.decimation) && level.decimation >= 1 && level.decimation <= 8;
		if (ok) level.box = take('b');
		if (ok && take(':')) ok = number(level.minPixels) && take('-') && number(level.maxPixels);
		ok = ok && (level.maxPixels == 0 || level.maxPixels >= level.minPixels) && out.size() < 4 && (at == text.size() || take(';'));
		if (!ok) { out.clear(); return false; }
		out.push_back(level);
	}
	return true;
}

// The runtime-tunable detector knobs, shared by both backends so a sink can be rebuilt (backend
// switch, frame-size change) with exactly the same settings.
//   nthreads     <= 0: the backend's own default (CPU: apriltag's 1; Vulkan: hardware_concurrency)
//   quadDecimate <= 0: the backend's own default (2 for both). Vulkan only supports integers and
//                      needs the frame to be divisible by it - see VkApriltagBackend.
//   refineEdges:       libapriltag's refine_edges (gradient-based corner refinement). Default true; offsets
//                      decimation's coarser quads.
//   refineMode:        which implementation refineEdges uses (see RefineEdgesMode); ignored when refineEdges is false or on the CPU backend.
//   family:            which tag family to detect.
//   quadSigma:         gaussian blur applied before the quad search (apriltag's quad_sigma; 0 = none). CPU backend only: the GPU pipeline has
//                      no blur stage, so GetQuadSigmaSupported() is false there.
//   gpuDevice:         Vulkan backend only: index into the Vulkan device list (see ApriltagDetector::ListGpuDevices); -1 picks the best device
//                      automatically. An index that doesn't exist makes the Vulkan backend fail to build, so the detector falls back to CPU.
//   probeMargin:       Vulkan backend only (needs refineEdges): a quad whose decision margin before edge refinement is below this many grey levels
//                      skips refinement, since it cannot be a tag. 0 (the default) refines every quad. APRILTAG_VK_PROBE_MARGIN overrides it.
//   maxHamming:        how many corrupted bits a tag may have and still decode (0 to 2; more makes the decode tables huge). Default 2.
//   minWhiteBlackDiff, minClusterPixels, minTagPixels: Vulkan backend only, the blob filters of the quad search. A pixel pair must differ by at
//                      least minWhiteBlackDiff grey levels to count as an edge, a connected cluster needs minClusterPixels pixels, and minTagPixels
//                      (0 = off) is the smallest tag side in full-resolution pixels (it raises the cluster minimum to match). 0 keeps the library's
//                      default for the first two. Raising them discards clutter before the CPU quad fit, which costs more the more blobs there are.
//   hullQuad:          Vulkan backend only: also fits a quad to the convex hull of a blob, which recovers tags whose border is partly covered.
//   polish:            Vulkan backend only: fits the whole tag's appearance for more precise corners, at a higher CPU cost.
//   smallTagRescue:    Vulkan backend only: finds tags below about 24 pixels that the decimated image loses.
//   mode, pipelineDepth (1 or 2, PIPELINED only), trackingAsync (TRACKING only: new tags are found on a background thread): Vulkan backend only.
//   levels:            Vulkan backend only, SYNC mode only: several decimations at once (see ParseApriltagLevels); empty uses quadDecimate alone.
//   gpuRefine, gpuPolish (with polish): Vulkan backend only, SYNC mode, integrated GPUs: on crowded frames (about 16 tags or more) part of the corner
//                      refinement and of the polish runs on the GPU. The same tags are found; gpuPolish can move a corner by a hair.
//   cpuThreshold:      Vulkan backend only: thresholds on the CPU together with the decimation.
//   gpuDeviceId:       Vulkan backend only: a GPU by identity (ApriltagDetector::ListGpuDeviceIds); wins over gpuDevice when set. A GPU that
//                      is not there makes the Vulkan backend fail to build, like a bad index.
// The next ones are applied by ApriltagDetector after detection, on either backend:
//   decisionMargin:    detections with a lower decision margin are dropped (0 keeps every detection).
//   multiTag:          solve one pose from every tag with a known field position (needs a field layout and calibration).
//   singleTagPose:     estimate a pose for each tag by itself; off publishes only the tag's image position.
struct ApriltagTuning {
	int nthreads = 0;
	float quadDecimate = 0.0f;
	bool refineEdges = true;
	RefineEdgesMode refineMode = REFINE_EXACT; // vkapriltag 2.0 ignores it (see RefineEdgesMode)
	ApriltagFamilyKind family = APRILTAG_FAMILY_36H11;
	float quadSigma = 0.0f;
	int maxHamming = 2;
	int gpuDevice = -1;
	float probeMargin = 0.0f;
	int minWhiteBlackDiff = 0;
	int minClusterPixels = 0;
	int minTagPixels = 0;
	bool hullQuad = false;
	bool polish = false;
	bool smallTagRescue = false;
	ApriltagModeKind mode = APRILTAG_MODE_SYNC;
	int pipelineDepth = 1;
	bool trackingAsync = false;
	std::string levels;
	bool gpuRefine = false;
	bool gpuPolish = false;
	bool cpuThreshold = false;
	std::string gpuDeviceId;
	float decisionMargin = 0.0f;
	bool multiTag = true;
	bool singleTagPose = true;
};

// Detection-only backend abstraction: both implementations return a zarray_t* of apriltag_detection_t* from the same
// apriltag library, so pose estimation, JSON and annotation are backend-independent.
class IApriltagBackend {
public:
	virtual ~IApriltagBackend() = default;

	// returns a zarray_t* of apriltag_detection_t*, owned by the backend and valid until the next Detect() or destruction
	virtual zarray_t* Detect(const cv::Mat& grayFrame) = 0;

	// releases a result previously returned by Detect() - CPU uses apriltag_detections_destroy,
	// Vulkan's TagDecoder owns its own zarray_t internally and this is a no-op for it
	virtual void ReleaseResult(zarray_t* detections) = 0;

	virtual std::string Name() const = 0;

	// Runtime tuning knobs, reporting what is actually in effect rather than what was requested. CpuApriltagBackend backs
	// all three directly; VkApriltagBackend maps GetThreads() to cpu_threads and fixes its integer decimation at construction.
	// GetQuadDecimateSupported() says whether a control would do anything.
	virtual int GetThreads() const = 0;
	virtual float GetQuadDecimate() const = 0;
	virtual bool GetQuadDecimateSupported() const = 0;
	virtual bool GetRefineEdges() const = 0;
	// the refine implementation in effect, and whether the backend lets it be chosen (false: CPU always runs REFINE_UPSTREAM)
	virtual RefineEdgesMode GetRefineMode() const = 0;
	virtual bool GetRefineModeSupported() const = 0;
	// the family, blur and hamming limit in effect (see ApriltagTuning); GetQuadSigmaSupported() says whether the blur does anything
	virtual ApriltagFamilyKind GetFamily() const = 0;
	virtual float GetQuadSigma() const = 0;
	virtual bool GetQuadSigmaSupported() const = 0;
	virtual int GetMaxHamming() const = 0;
	// where the last Detect() spent its time, as (stage, microseconds), for the node's stage profile. Empty for a backend that does not break
	// its work down (the whole call is then profiled as "detect").
	virtual void LastStageTimingsUs(std::vector<std::pair<std::string, double>>& out) const { (void)out; }
	// writes the Vulkan-only options in effect (hullQuad .. levels) into `tuning`; the CPU backend has none of them and reports them off
	virtual void ReportVulkanOptions(ApriltagTuning& tuning) const
	{
		tuning.hullQuad = tuning.polish = tuning.smallTagRescue = tuning.trackingAsync = false;
		tuning.gpuRefine = tuning.gpuPolish = tuning.cpuThreshold = false;
		tuning.mode = APRILTAG_MODE_SYNC;
		tuning.pipelineDepth = 1;
		tuning.levels.clear();
	}
	// A pipelined backend returns the detections of an earlier frame. After Detect(): whether it returned any frame's result (false while the
	// pipeline fills), and how many frames it has been given and not yet returned.
	virtual bool LastResultReady() const { return true; }
	virtual size_t FramesInFlight() const { return 0; }
	// the GPU the backend runs on; empty on the CPU backend
	virtual std::string GetGpuDeviceName() const { return std::string(); }
	// the margin gate in effect (see ApriltagTuning::probeMargin); 0 on the CPU backend, which has none
	virtual float GetProbeMargin() const { return 0.0f; }
	// how the last frame reached the detector: "host-import" (the GPU read the pooled frame in place), "copy" (uploaded), or "" on the CPU backend
	virtual std::string GetIngestMode() const { return std::string(); }
};
