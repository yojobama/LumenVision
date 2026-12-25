#pragma once
#include "ISink.h"
#include "ISource.h"
#include "IApriltagBackend.h"
#include "AprilTagFieldLayout.h"
#include "CameraCalibrationResult.h"
#include "CoordinateFrames.h"
#include <apriltag/apriltag_pose.h>
#include <opencv2/opencv.hpp>
#include <opencv2/calib3d.hpp> // cv::undistortPoints - not pulled in by <opencv2/opencv.hpp> alone
#include <atomic>
#include <deque>
#include <memory>
#include <mutex>

class Logger;

class ApriltagDetector : public ISink, public ISource
{
public:
	// See ApriltagTuning for what each knob's default means. Tuning is runtime-adjustable via
	// SinkManager.SetApriltagBackend. frameWidth/frameHeight are a hint for Vulkan and may be 0: the
	// GPU pipeline is sized to the first real frame (and rebuilt if the size changes).
	ApriltagDetector(std::shared_ptr<Logger> logger, std::string id, CameraCalibrationResult calibrationResult,
		double tagSize /* metres */,
		ApriltagBackendKind backendKind = APRILTAG_BACKEND_CPU,
		int frameWidth = 0, int frameHeight = 0,
		ApriltagTuning tuning = ApriltagTuning());
	~ApriltagDetector();

	// backend actually running; falls back to CPU if Vulkan is unavailable. Reports the request
	// until the first frame of a Vulkan-requested detector.
	std::string GetBackendName() const;
	ApriltagBackendKind GetBackendKind() const;

	// lets a caller rebuild an equivalent detector (e.g. to switch backend) without separate tracking
	double GetTagSize() const { return m_DetectionInfo.tagsize; }
	CameraCalibrationResult GetCalibration() const;
	// Gives a running detector its camera's calibration, used from the next frame; an empty one (fx/fy 0) removes it.
	void SetCalibration(const CameraCalibrationResult& calibration);
	bool HasCalibration() const;

	// Pass-throughs to the active backend (or the requested tuning while a Vulkan backend is pending).
	int GetThreads() const;
	float GetQuadDecimate() const;
	bool GetQuadDecimateSupported() const;
	bool GetRefineEdges() const;
	RefineEdgesMode GetRefineMode() const;
	bool GetRefineModeSupported() const;
	ApriltagFamilyKind GetFamily() const;
	float GetQuadSigma() const;
	bool GetQuadSigmaSupported() const;
	int GetMaxHamming() const;
	// the GPU the Vulkan backend runs on (empty on CPU), and every Vulkan device a sink could be pointed at
	std::string GetGpuDeviceName() const;
	// the Vulkan backend's pre-refinement margin gate in effect (0 = off, and always 0 on CPU)
	float GetProbeMargin() const;
	// how the Vulkan backend's last frame reached the GPU ("host-import" or "copy"); empty on CPU
	std::string GetIngestMode() const;
	static std::vector<std::string> ListGpuDevices();
	// what was requested at construction
	ApriltagTuning GetRequestedTuning() const { return m_Tuning; }
	// the tuning in effect: what the backend reports for the knobs it owns, the requested values for the ones the detector applies itself
	ApriltagTuning GetEffectiveTuning() const;

	// Loads a WPILib-format AprilTagFieldLayout JSON file, enabling multi-tag PnP: every visible tag with
	// a known field pose feeds one solvePnP, publishing a field-relative camera pose. False on load failure.
	bool LoadFieldLayout(const std::string& jsonPath) { return m_FieldLayout.LoadFromFile(jsonPath); }
	size_t GetFieldLayoutTagCount() const { return m_FieldLayout.size(); }

	// Enables the constrained solve: a robot flat on the floor, found from every visible tag with a known field pose, starting from
	// this robot pose (x, y in metres, yaw in radians) and with the camera at `robotToCamera` (WPILib axes). Needs a calibration and a field
	// layout; its result rides in the envelope as "constrained". Call again each loop to keep the seed current.
	void SetConstrainedSeed(double x, double y, double yawRadians, const frames::Pose3& robotToCamera);

	// The multi-tag PnP solve, public static so it can be unit-tested. Returns a null json if
	// tagCount < 2 or solvePnP fails; see ApriltagDetector.cpp for the field-to-camera convention.
	static nlohmann::json SolveMultiTagPnP(
		const std::vector<cv::Point3d>& objectPoints, const std::vector<cv::Point2d>& imagePoints,
		const cv::Mat& cameraMatrix, const cv::Mat& distCoeffs, int tagCount);
private:
	void Process(const std::vector<SourceResult>& results) override;

	// Calibration intrinsics/distortion/resolution as a JSON sibling of "tags"/"multiTag"; null when
	// m_HasCalibration is false.
	nlohmann::json BuildCalibrationJson() const;

	// Builds the backend for the requested kind at the given frame size; Vulkan falls back to CPU
	// on any failure. Caller must hold m_BackendMutex.
	void BuildBackendLocked(int frameWidth, int frameHeight);

	// m_Backend is swapped by Process() (first frame / size change) while API threads read it through
	// the getters above, so those take the lock. Process() is the only writer and needn't lock.
	mutable std::mutex m_BackendMutex;
	std::unique_ptr<IApriltagBackend> m_Backend; // null only while a Vulkan build is pending
	ApriltagBackendKind m_RequestedBackendKind = APRILTAG_BACKEND_CPU;
	ApriltagBackendKind m_ActiveBackendKind = APRILTAG_BACKEND_CPU;
	ApriltagTuning m_Tuning;
	// set once Vulkan failed to build - so a missing GPU is logged once, not retried every frame
	bool m_VulkanUnavailable = false;

	std::shared_ptr<Logger> m_Logger;
	apriltag_detection_info_t m_DetectionInfo;

	// The frames a pipelined backend has been given and not yet returned, oldest first (in the other modes just the current one): its detections
	// belong to the front frame, which is annotated and published with that frame's capture time. Holding the Frame also keeps the pixels the GPU
	// is still reading alive.
	struct PendingFrame {
		Frame frame;
		uint64_t captureTimeUs;
	};
	std::deque<PendingFrame> m_Pending;

	// consecutive failed Vulkan detections; at kMaxGpuFailures the detector stays on the CPU backend
	static constexpr int kMaxGpuFailures = 3;
	int m_GpuFailures = 0;
	// drops the backend and every frame it still holds (the backend goes first: it may be reading them)
	void DropBackendLocked();

	// A tag's pose in the camera frame: row-major 3x3 rotation and translation in metres, plus the object-space fit error.
	struct TagPoseData {
		double R[9] = {};
		double t[3] = {};
		double error = 0.0;
	};
	// Both solutions of the planar-pose ambiguity: `best` has the lower error; `alternate` only exists when a second minimum was found.
	struct SolvedTagPose {
		TagPoseData best;
		TagPoseData alternate;
		bool hasAlternate = false;
	};
	// Solves a tag's pose from its (undistorted) corners with libapriltag's estimate_tag_pose_orthogonal_iteration (vkapriltag 2.0 no longer
	// exposes its pose estimator, and its detector's own pose has no undistorted-corner path). Caller must hold m_CalibrationMutex and have calibration.
	bool SolveTagPose(const apriltag_detection_t& poseDetection, SolvedTagPose& out);
	// the CameraCalibrationResult as constructed, kept verbatim (rms/imageWidth/imageHeight are lost in
	// m_CameraMatrix/m_DistCoeffs) so GetCalibration() can return it unchanged
	CameraCalibrationResult m_OriginalCalibration;
	// held while a batch of frames is processed and while the calibration is replaced, so a frame never sees half of one
	mutable std::recursive_mutex m_CalibrationMutex;
	// Process holds m_CalibrationMutex for a whole frame and, when the detector cannot keep up, takes it again at once; std mutexes are
	// not fair, so everyone else counts themselves here while they wait and Process lets them in first.
	mutable std::atomic<int> m_CalibrationWaiters{ 0 };
	std::unique_lock<std::recursive_mutex> LockCalibration() const;

	// present only when the calibration had distortion coefficients; otherwise pose estimation runs on
	// the raw corners
	bool m_HasDistortion = false;
	cv::Mat m_CameraMatrix;
	cv::Mat m_DistCoeffs;

	// false when constructed without a real calibration (fx/fy left at 0.0). estimate_tag_pose returns
	// invalid pointers for fx=fy=0, so pose estimation is skipped entirely without valid intrinsics.
	bool m_HasCalibration = false;

	// A calibration belongs to one picture size. When frames arrive at another size (the camera mode was changed after calibrating),
	// m_CameraMatrix and m_DetectionInfo hold the intrinsics scaled to the frame when the shape is the same, and m_PoseUsable is false when it
	// is not (a different aspect ratio means a crop or another sensor mode: scaling would give wrong distances, so no pose is published).
	// Both are set for the frame size in m_AppliedWidth/Height by ApplyFrameSizeLocked; the caller holds m_CalibrationMutex.
	bool m_PoseUsable = false;
	int m_AppliedWidth = 0;
	int m_AppliedHeight = 0;
	void ApplyFrameSizeLocked(int frameWidth, int frameHeight);

	// the size the current backend was built for, and whether it is the CPU one only because the GPU one could not be built for that size
	cv::Size m_BackendSize;
	bool m_CpuFallbackForSize = false;


	AprilTagFieldLayout m_FieldLayout;

	std::mutex m_ConstrainedMutex;
	bool m_HasConstrainedSeed = false;
	double m_ConstrainedSeedX = 0.0, m_ConstrainedSeedY = 0.0, m_ConstrainedSeedYaw = 0.0;
	frames::Pose3 m_RobotToCamera;
};
