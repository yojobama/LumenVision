#include <catch2/catch_test_macros.hpp>
#include "ApriltagDetector.h"
#include "CpuApriltagBackend.h"
#include "FramePool.h"
#include <catch2/generators/catch_generators.hpp>
#include <catch2/catch_approx.hpp>
#include <cstdlib>
#ifdef LUMEN_WITH_VULKAN_APRILTAG
#include "VkApriltagBackend.h"
#endif

// The refine-edges mode is only honoured by the Vulkan backend; none of these tests needs a GPU.

TEST_CASE("the CPU backend ignores the refine mode and reports it unsupported", "[apriltag][tuning]") {
	ApriltagTuning tuning;
	tuning.nthreads = 1;
	tuning.refineMode = REFINE_ULTRAFAST;
	CpuApriltagBackend backend(tuning);

	REQUIRE_FALSE(backend.GetRefineModeSupported());
	REQUIRE(backend.GetRefineMode() == REFINE_UPSTREAM);
	REQUIRE(backend.GetRefineEdges());
}

TEST_CASE("a default tuning keeps the bit-identical exact refine mode", "[apriltag][tuning]") {
	REQUIRE(ApriltagTuning().refineMode == REFINE_EXACT);
}

TEST_CASE("ApriltagDetector passes the refine mode support flag through from its backend", "[apriltag][tuning]") {
	ApriltagTuning tuning;
	tuning.refineMode = REFINE_FAST;
	ApriltagDetector detector(nullptr, "tuning-test", CameraCalibrationResult(), 0.1651, APRILTAG_BACKEND_CPU, 0, 0, tuning);

	REQUIRE_FALSE(detector.GetRefineModeSupported());
	REQUIRE(detector.GetRefineMode() == REFINE_UPSTREAM);
	REQUIRE(detector.GetRequestedTuning().refineMode == REFINE_FAST);
}

#ifdef LUMEN_WITH_VULKAN_APRILTAG
TEST_CASE("the Vulkan backend reports vkapriltag 2.0's one refinement whatever mode is requested", "[apriltag][tuning]") {
	// vkapriltag 2.0 removed the fast, ultrafast and upstream methods; the requested mode stays in the tuning but changes nothing
	const std::vector<std::string> devices = VkApriltagBackend::ListDevices(); // callable without a GPU (empty then)
	if (devices.empty()) SKIP("no Vulkan device");
	for (RefineEdgesMode mode : { REFINE_UPSTREAM, REFINE_EXACT, REFINE_FAST, REFINE_ULTRAFAST }) {
		ApriltagTuning tuning;
		tuning.refineMode = mode;
		std::unique_ptr<VkApriltagBackend> built;
		try {
			built = std::make_unique<VkApriltagBackend>(640, 480, tuning);
		} catch (const std::exception& e) {
			SKIP("no usable Vulkan compute device (" << e.what() << ")"); // a software-only device is refused by the library
		}
		VkApriltagBackend& backend = *built;
		REQUIRE(backend.GetRefineMode() == REFINE_PROFILE);
		REQUIRE_FALSE(backend.GetRefineModeSupported());
	}
}
#endif

// ---- family, blur, hamming and the detector-side filters ----

#include "ApriltagFamily.h"
#include <chrono>
#include <filesystem>
#include <fstream>
#include <thread>

namespace {

// a tag of this family, scaled up and padded with white so the quad finder has a clean edge to follow
cv::Mat RenderTag(ApriltagFamilyKind kind, int id)
{
	apriltag_family_t* family = CreateApriltagFamily(kind);
	image_u8_t* image = apriltag_to_image(family, static_cast<uint32_t>(id));
	cv::Mat cells(image->height, image->width, CV_8UC1, image->buf, image->stride);
	cv::Mat scaled;
	cv::resize(cells, scaled, cv::Size(), 40, 40, cv::INTER_NEAREST);
	cv::Mat padded;
	cv::copyMakeBorder(scaled, padded, 60, 60, 60, 60, cv::BORDER_CONSTANT, cv::Scalar(255));
	image_u8_destroy(image);
	DestroyApriltagFamily(kind, family);
	return padded;
}

std::vector<int> DetectedIds(CpuApriltagBackend& backend, const cv::Mat& gray)
{
	std::vector<int> ids;
	zarray_t* detections = backend.Detect(gray);
	for (int i = 0; i < zarray_size(detections); i++) {
		apriltag_detection_t* detection;
		zarray_get(detections, i, &detection);
		ids.push_back(detection->id);
	}
	backend.ReleaseResult(detections);
	return ids;
}

class StillFrameSource : public ISource {
public:
	StillFrameSource(std::shared_ptr<Logger> logger, std::string id, cv::Mat gray)
		: ISource(logger, id), m_Bgr()
	{
		cv::cvtColor(gray, m_Bgr, cv::COLOR_GRAY2BGR);
	}

protected:
	void CaptureFrame() override {
		SetLatestResult(SourceResult(std::nullopt, m_Bgr));
		std::this_thread::sleep_for(std::chrono::milliseconds(5));
	}

private:
	cv::Mat m_Bgr;
};

// runs a detector on one still image for a moment and returns its envelope
nlohmann::json DetectOnce(const cv::Mat& gray, ApriltagTuning tuning)
{
	auto logger = std::make_shared<Logger>("LumenCoreTests-apriltag-tuning.log");
	auto source = std::make_shared<StillFrameSource>(logger, "tuning-source", gray);
	const double focal = 700.0;
	CameraCalibrationResult calibration(focal, focal, gray.cols / 2.0, gray.rows / 2.0, 0.2, {}, gray.cols, gray.rows);
	ApriltagDetector detector(logger, "tuning-detector", calibration, 0.1651, APRILTAG_BACKEND_CPU, 0, 0, tuning);

	REQUIRE(detector.BindSource(source));
	source->Toggle(true);
	static_cast<ISink&>(detector).Toggle(true);
	std::this_thread::sleep_for(std::chrono::milliseconds(300));
	source->Toggle(false);
	static_cast<ISink&>(detector).Toggle(false);

	SourceResult result = detector.GetLatestResult();
	REQUIRE(result.json.has_value());
	return *result.json;
}

}

TEST_CASE("each tag family is detected only by a backend set to that family", "[apriltag][tuning]") {
	const ApriltagFamilyKind kind = GENERATE(APRILTAG_FAMILY_36H11, APRILTAG_FAMILY_16H5, APRILTAG_FAMILY_25H9, APRILTAG_FAMILY_STANDARD41H12);
	INFO("family " << static_cast<int>(kind));
	const cv::Mat image = RenderTag(kind, 3);

	ApriltagTuning matching;
	matching.family = kind;
	CpuApriltagBackend sameFamily(matching);
	REQUIRE(sameFamily.GetFamily() == kind);
	REQUIRE(DetectedIds(sameFamily, image) == std::vector<int>{ 3 });

	if (kind != APRILTAG_FAMILY_36H11) {
		CpuApriltagBackend defaultFamily; // tag36h11
		REQUIRE(DetectedIds(defaultFamily, image).empty());
	}
}

TEST_CASE("the hamming limit is clamped and the blur is reported", "[apriltag][tuning]") {
	ApriltagTuning tuning;
	tuning.maxHamming = 7;
	tuning.quadSigma = 0.8f;
	CpuApriltagBackend backend(tuning);

	REQUIRE(backend.GetMaxHamming() == 2);
	REQUIRE(backend.GetQuadSigma() == 0.8f);
	REQUIRE(backend.GetQuadSigmaSupported());

	tuning.maxHamming = -3;
	REQUIRE(CpuApriltagBackend(tuning).GetMaxHamming() == 0);
	REQUIRE(ApriltagTuning().maxHamming == 2); // the old behaviour: add_family's default of two corrected bits
}

TEST_CASE("the detector drops tags below the decision margin cutoff", "[apriltag][tuning]") {
	const cv::Mat image = RenderTag(APRILTAG_FAMILY_36H11, 5);

	ApriltagTuning lenient;
	nlohmann::json kept = DetectOnce(image, lenient);
	REQUIRE(kept["tags"].size() == 1);
	REQUIRE(kept["tags"][0]["id"] == 5);

	ApriltagTuning strict;
	strict.decisionMargin = 1.0e6f;
	REQUIRE(DetectOnce(image, strict)["tags"].empty());
}

TEST_CASE("turning single-tag poses off keeps the tag but drops its pose", "[apriltag][tuning]") {
	const cv::Mat image = RenderTag(APRILTAG_FAMILY_36H11, 5);

	ApriltagTuning withPose;
	nlohmann::json posed = DetectOnce(image, withPose);
	REQUIRE(posed["tags"][0].contains("pose"));

	ApriltagTuning noPose;
	noPose.singleTagPose = false;
	nlohmann::json flat = DetectOnce(image, noPose);
	REQUIRE(flat["tags"].size() == 1);
	REQUIRE_FALSE(flat["tags"][0].contains("pose"));
}

TEST_CASE("the detector reports the tuning in effect, including the knobs it applies itself", "[apriltag][tuning]") {
	ApriltagTuning tuning;
	tuning.family = APRILTAG_FAMILY_16H5;
	tuning.quadSigma = 0.5f;
	tuning.decisionMargin = 12.5f;
	tuning.multiTag = false;
	ApriltagDetector detector(nullptr, "tuning-effective", CameraCalibrationResult(), 0.1651, APRILTAG_BACKEND_CPU, 0, 0, tuning);

	ApriltagTuning effective = detector.GetEffectiveTuning();
	REQUIRE(effective.family == APRILTAG_FAMILY_16H5);
	REQUIRE(effective.quadSigma == 0.5f);
	REQUIRE(effective.decisionMargin == 12.5f);
	REQUIRE_FALSE(effective.multiTag);
	REQUIRE(detector.GetQuadSigmaSupported());
}

TEST_CASE("pooled frames are page-aligned, sized in whole pages, and recycled at the same address", "[framepool]") {
	std::shared_ptr<void> owner;
	cv::Mat first = FramePool::Instance().Acquire(481, 641, CV_8UC1, owner);
	const uint8_t* address = first.data;
	REQUIRE(reinterpret_cast<uintptr_t>(address) % FramePool::kBlockAlignment == 0);
	const size_t capacity = FramePool::Instance().BlockCapacity(address);
	REQUIRE(capacity >= 481u * 641u);
	REQUIRE(capacity % FramePool::kBlockAlignment == 0);
	REQUIRE(first.isContinuous());

	std::vector<uint8_t> foreign(16);
	REQUIRE(FramePool::Instance().BlockCapacity(foreign.data()) == 0);
	REQUIRE(FramePool::Instance().BlockCapacity(address + 1) == 0);

	first.release();
	owner.reset();
	std::shared_ptr<void> again;
	cv::Mat second = FramePool::Instance().Acquire(481, 641, CV_8UC1, again);
	REQUIRE(second.data == address);
}

TEST_CASE("a running detector given its camera's calibration afterwards starts posing, and a field layout then yields a multi-tag pose", "[apriltag][calibration]") {
	// two tags side by side: a multi-tag pose needs at least two layout tags in view
	cv::Mat image;
	cv::hconcat(RenderTag(APRILTAG_FAMILY_36H11, 3), RenderTag(APRILTAG_FAMILY_36H11, 4), image);
	auto logger = std::make_shared<Logger>("LumenCoreTests-apriltag-calibration.log");
	auto source = std::make_shared<StillFrameSource>(logger, "calibration-source", image);

	// a sink made from the graph starts like this: no calibration at all
	ApriltagDetector detector(logger, "calibration-detector", CameraCalibrationResult(), 0.1651, APRILTAG_BACKEND_CPU);
	REQUIRE_FALSE(detector.HasCalibration());

	const std::filesystem::path layoutPath = std::filesystem::temp_directory_path() / "lumen-calibration-test-layout.json";
	{
		std::ofstream layout(layoutPath);
		layout << R"({"tags":[{"ID":3,"pose":{"translation":{"x":4.0,"y":2.0,"z":0.5},"rotation":{"quaternion":{"W":1.0,"X":0.0,"Y":0.0,"Z":0.0}}}},{"ID":4,"pose":{"translation":{"x":4.0,"y":2.5,"z":0.5},"rotation":{"quaternion":{"W":1.0,"X":0.0,"Y":0.0,"Z":0.0}}}}],"field":{"length":16.5,"width":8.2}})";
	}
	REQUIRE(detector.LoadFieldLayout(layoutPath.string()));
	REQUIRE(detector.GetFieldLayoutTagCount() == 2);

	REQUIRE(detector.BindSource(source));
	source->Toggle(true);
	static_cast<ISink&>(detector).Toggle(true);
	std::this_thread::sleep_for(std::chrono::milliseconds(300));

	nlohmann::json before = *detector.GetLatestResult().json;
	REQUIRE(before["tags"].size() == 2);
	REQUIRE(before["calibration"].is_null());
	REQUIRE_FALSE(before["tags"][0].contains("pose")); // the layout is loaded and the tag is seen, but without intrinsics nothing can be posed
	REQUIRE(before["multiTag"].is_null());

	const double focal = 700.0;
	detector.SetCalibration(CameraCalibrationResult(focal, focal, image.cols / 2.0, image.rows / 2.0, 0.2, {}, image.cols, image.rows));
	REQUIRE(detector.HasCalibration());
	std::this_thread::sleep_for(std::chrono::milliseconds(300));

	nlohmann::json after = *detector.GetLatestResult().json;
	REQUIRE_FALSE(after["calibration"].is_null());
	REQUIRE(after["calibration"]["fx"] == focal);
	REQUIRE(after["tags"][0].contains("pose"));
	REQUIRE_FALSE(after["multiTag"].is_null());
	REQUIRE(after["multiTag"]["fiducialIds"].size() == 2);

	// taking it away again returns to the uncalibrated behaviour
	detector.SetCalibration(CameraCalibrationResult());
	std::this_thread::sleep_for(std::chrono::milliseconds(300));
	REQUIRE(detector.GetLatestResult().json->at("calibration").is_null());

	source->Toggle(false);
	static_cast<ISink&>(detector).Toggle(false);
	std::filesystem::remove(layoutPath);
}

TEST_CASE("a tag is found in a crop of a larger grey frame, which is a view with the parent's row stride", "[apriltag][crop]") {
	// the left half is plain white, the tag is in the right half - as one eye of a side-by-side stereo camera sees it
	const cv::Mat tag = RenderTag(APRILTAG_FAMILY_36H11, 3);
	cv::Mat wide(tag.rows, tag.cols * 2, CV_8UC1, cv::Scalar(255));
	tag.copyTo(wide(cv::Rect(tag.cols, 0, tag.cols, tag.rows)));

	const cv::Mat rightEye = wide(cv::Rect(tag.cols, 0, tag.cols, tag.rows));
	REQUIRE_FALSE(rightEye.isContinuous()); // the situation under test: step is the parent's, not the crop's width
	const cv::Mat leftEye = wide(cv::Rect(0, 0, tag.cols, tag.rows));

	CpuApriltagBackend cpu;
	REQUIRE(DetectedIds(cpu, rightEye) == std::vector<int>{ 3 });
	REQUIRE(DetectedIds(cpu, leftEye).empty());

#ifdef LUMEN_WITH_VULKAN_APRILTAG
	ApriltagTuning tuning;
	tuning.quadDecimate = 1.0f;
	std::unique_ptr<VkApriltagBackend> vulkan;
	try {
		vulkan = std::make_unique<VkApriltagBackend>(tag.cols, tag.rows, tuning);
	} catch (const std::exception&) {
		return; // no Vulkan device here; the CPU half above still ran
	}
	zarray_t* found = vulkan->Detect(rightEye);
	REQUIRE(zarray_size(found) == 1);
	apriltag_detection_t* detection;
	zarray_get(found, 0, &detection);
	REQUIRE(detection->id == 3);
	const double x = detection->c[0], y = detection->c[1];
	// the same answer as for a packed copy of the same pixels
	zarray_t* packedFound = vulkan->Detect(rightEye.clone());
	REQUIRE(zarray_size(packedFound) == 1);
	apriltag_detection_t* packedDetection;
	zarray_get(packedFound, 0, &packedDetection);
	REQUIRE(packedDetection->c[0] == Catch::Approx(x).margin(1e-3));
	REQUIRE(packedDetection->c[1] == Catch::Approx(y).margin(1e-3));
	REQUIRE(zarray_size(vulkan->Detect(leftEye)) == 0);
#endif
}

TEST_CASE("the margin gate is off by default and the CPU backend, which has none, always reports it off", "[apriltag][tuning]") {
	REQUIRE(ApriltagTuning().probeMargin == 0.0f);

	ApriltagTuning tuning;
	tuning.probeMargin = 12.0f;
	ApriltagDetector detector(nullptr, "tuning-probe-margin", CameraCalibrationResult(), 0.1651, APRILTAG_BACKEND_CPU, 0, 0, tuning);
	REQUIRE(detector.GetRequestedTuning().probeMargin == 12.0f);
	REQUIRE(detector.GetProbeMargin() == 0.0f);
	REQUIRE(detector.GetEffectiveTuning().probeMargin == 0.0f);
}

#ifdef LUMEN_WITH_VULKAN_APRILTAG
TEST_CASE("the Vulkan backend applies the margin gate and still finds a clean tag", "[hitl][vulkan][apriltag][tuning]") {
	const cv::Mat image = RenderTag(APRILTAG_FAMILY_36H11, 3);
	ApriltagTuning tuning;
	tuning.quadDecimate = 1.0f;
	tuning.probeMargin = 10.0f;
	std::unique_ptr<VkApriltagBackend> backend;
	try {
		backend = std::make_unique<VkApriltagBackend>(image.cols, image.rows, tuning);
	} catch (const std::exception& e) {
		SKIP("no usable Vulkan compute device (" << e.what() << ")");
	}
	REQUIRE(backend->GetProbeMargin() == 10.0f);

	zarray_t* detections = backend->Detect(image);
	REQUIRE(zarray_size(detections) == 1);
	apriltag_detection_t* detection;
	zarray_get(detections, 0, &detection);
	REQUIRE(detection->id == 3);
}

TEST_CASE("the Vulkan backend reads a pooled frame in place and finds the same tag as an uploaded copy", "[hitl][vulkan][apriltag][tuning]") {
	const cv::Mat image = RenderTag(APRILTAG_FAMILY_36H11, 3);
	ApriltagTuning tuning;
	tuning.quadDecimate = 1.0f;
	std::unique_ptr<VkApriltagBackend> backend;
	try {
		backend = std::make_unique<VkApriltagBackend>(image.cols, image.rows, tuning);
	} catch (const std::exception& e) {
		SKIP("no usable Vulkan compute device (" << e.what() << ")");
	}

	auto corners = [&](const cv::Mat& frame) {
		zarray_t* detections = backend->Detect(frame);
		REQUIRE(zarray_size(detections) == 1);
		apriltag_detection_t* detection;
		zarray_get(detections, 0, &detection);
		REQUIRE(detection->id == 3);
		std::vector<cv::Point2d> points;
		for (auto& p : detection->p) points.emplace_back(p[0], p[1]);
		return points;
	};

	std::shared_ptr<void> owner;
	cv::Mat pooled = FramePool::Instance().Acquire(image.rows, image.cols, CV_8UC1, owner);
	image.copyTo(pooled);

	const std::vector<cv::Point2d> uploaded = corners(image); // not a pool buffer: always uploaded
	REQUIRE(backend->GetIngestMode() == "copy");
	const std::vector<cv::Point2d> inPlace = corners(pooled);
	const bool importable = backend->GetIngestMode() == "host-import";
	WARN("host import " << (importable ? "active" : "not available on this device"));
	for (size_t i = 0; i < 4; i++) {
		REQUIRE(inPlace[i].x == Catch::Approx(uploaded[i].x).margin(1e-4));
		REQUIRE(inPlace[i].y == Catch::Approx(uploaded[i].y).margin(1e-4));
	}
	// a second frame in the same buffer is still read correctly after the first import
	image.copyTo(pooled);
	corners(pooled);
}

TEST_CASE("Vulkan sinks share one context per GPU, each with its own lane, and it is released with the last of them", "[hitl][vulkan][apriltag][tuning]") {
	const cv::Mat image = RenderTag(APRILTAG_FAMILY_36H11, 3);
	ApriltagTuning tuning;
	tuning.quadDecimate = 1.0f;
	REQUIRE(VkApriltagBackend::LiveContextCount() == 0);

	std::unique_ptr<VkApriltagBackend> first, second, third;
	try {
		first = std::make_unique<VkApriltagBackend>(image.cols, image.rows, tuning);
	} catch (const std::exception& e) {
		SKIP("no usable Vulkan compute device (" << e.what() << ")");
	}
	second = std::make_unique<VkApriltagBackend>(image.cols, image.rows, tuning);
	// a different frame size is a different pipeline but the same device context
	third = std::make_unique<VkApriltagBackend>(image.cols / 2 * 2, image.rows, tuning);
	REQUIRE(VkApriltagBackend::LiveContextCount() == 1);
	REQUIRE(first->GetGpuDeviceName() == second->GetGpuDeviceName());

	for (VkApriltagBackend* backend : { first.get(), second.get(), third.get() }) {
		for (int frame = 0; frame < 3; frame++) { // interleaved, as sinks on separate cameras are
			zarray_t* detections = backend->Detect(image);
			REQUIRE(zarray_size(detections) == 1);
			apriltag_detection_t* detection;
			zarray_get(detections, 0, &detection);
			REQUIRE(detection->id == 3);
		}
	}

	first.reset();
	REQUIRE(VkApriltagBackend::LiveContextCount() == 1); // the others still hold it
	REQUIRE(zarray_size(second->Detect(image)) == 1);
	second.reset();
	third.reset();
	REQUIRE(VkApriltagBackend::LiveContextCount() == 0);

	// and a later sink gets a fresh one
	VkApriltagBackend again(image.cols, image.rows, tuning);
	REQUIRE(VkApriltagBackend::LiveContextCount() == 1);
	REQUIRE(zarray_size(again.Detect(image)) == 1);
}

TEST_CASE("the Vulkan backend detects every tag family too, and reports no blur support", "[hitl][vulkan][apriltag][tuning]") {
	const ApriltagFamilyKind kind = GENERATE(APRILTAG_FAMILY_36H11, APRILTAG_FAMILY_16H5, APRILTAG_FAMILY_25H9, APRILTAG_FAMILY_STANDARD41H12);
	INFO("family " << static_cast<int>(kind));
	const cv::Mat image = RenderTag(kind, 3);

	ApriltagTuning tuning;
	tuning.family = kind;
	tuning.quadDecimate = 1.0f;
	std::unique_ptr<VkApriltagBackend> backend;
	try {
		backend = std::make_unique<VkApriltagBackend>(image.cols, image.rows, tuning);
	} catch (const std::exception& e) {
		SKIP("no usable Vulkan compute device (" << e.what() << ")");
	}
	REQUIRE(backend->GetFamily() == kind);
	REQUIRE_FALSE(backend->GetQuadSigmaSupported());

	zarray_t* detections = backend->Detect(image);
	REQUIRE(zarray_size(detections) == 1);
	apriltag_detection_t* detection;
	zarray_get(detections, 0, &detection);
	REQUIRE(detection->id == 3);
}
#endif

// ---- tag poses against libapriltag's own estimate ----

#include <apriltag/apriltag_pose.h>
#include <apriltag/common/homography.h>

TEST_CASE("a tag's pose matches libapriltag's own estimate, with and without lens distortion", "[apriltag][pose]") {
	// the tag seen at an angle: a flat render warped by a homography
	cv::Mat flat = RenderTag(APRILTAG_FAMILY_36H11, 3);
	const std::vector<cv::Point2f> from = { { 0, 0 }, { (float)flat.cols, 0 }, { (float)flat.cols, (float)flat.rows }, { 0, (float)flat.rows } };
	const std::vector<cv::Point2f> to = { { 150, 120 }, { 470, 90 }, { 450, 400 }, { 170, 360 } };
	cv::Mat gray;
	cv::warpPerspective(flat, gray, cv::getPerspectiveTransform(from, to), cv::Size(640, 480), cv::INTER_LINEAR, cv::BORDER_CONSTANT, cv::Scalar(255));

	const double tagSize = 0.1651, focal = 600.0;
	for (const std::vector<double>& distortion : { std::vector<double>{}, std::vector<double>{ -0.18, 0.04, 0.0, 0.0, 0.0 } }) {
		CameraCalibrationResult calibration(focal, focal, 320.0, 240.0, 0.2, distortion, 640, 480);

		// what the detector publishes
		auto logger = std::make_shared<Logger>("LumenCoreTests-apriltag-pose.log");
		auto source = std::make_shared<StillFrameSource>(logger, "pose-source", gray);
		ApriltagDetector detector(logger, "pose-detector", calibration, tagSize, APRILTAG_BACKEND_CPU);
		REQUIRE(detector.BindSource(source));
		source->Toggle(true);
		static_cast<ISink&>(detector).Toggle(true);
		std::this_thread::sleep_for(std::chrono::milliseconds(300));
		source->Toggle(false);
		static_cast<ISink&>(detector).Toggle(false);
		nlohmann::json result = *detector.GetLatestResult().json;
		REQUIRE(result["tags"].size() == 1);
		const nlohmann::json& pose = result["tags"][0]["pose"];

		// libapriltag's estimate from the same detection, on corners undistorted the way the detector does it. Its corners put the first pixel's
		// centre at (0.5, 0.5) and the calibration at (0, 0), so the reference's principal point is half a pixel further on
		CpuApriltagBackend backend{ ApriltagTuning() };
		zarray_t* detections = backend.Detect(gray);
		REQUIRE(zarray_size(detections) == 1);
		apriltag_detection_t* detection;
		zarray_get(detections, 0, &detection);
		apriltag_detection_t undistorted = *detection;
		matd_t* homography = nullptr;
		if (!distortion.empty()) {
			std::vector<cv::Point2d> corners, flatCorners;
			for (int i = 0; i < 4; i++) corners.emplace_back(detection->p[i][0], detection->p[i][1]);
			cv::Mat K = cv::Mat(cv::Matx<double, 3, 3>(focal, 0, 320.5, 0, focal, 240.5, 0, 0, 1));
			cv::undistortPoints(corners, flatCorners, K, distortion, cv::noArray(), K);
			float correspondences[4][4];
			const float tagCorners[4][2] = { { -1, -1 }, { 1, -1 }, { 1, 1 }, { -1, 1 } };
			for (int i = 0; i < 4; i++) {
				undistorted.p[i][0] = flatCorners[i].x;
				undistorted.p[i][1] = flatCorners[i].y;
				correspondences[i][0] = tagCorners[i][0];
				correspondences[i][1] = tagCorners[i][1];
				correspondences[i][2] = static_cast<float>(flatCorners[i].x);
				correspondences[i][3] = static_cast<float>(flatCorners[i].y);
			}
			zarray_t* list = zarray_create(sizeof(float[4]));
			for (auto& c : correspondences) zarray_add(list, c);
			homography = homography_compute(list, HOMOGRAPHY_COMPUTE_FLAG_SVD);
			zarray_destroy(list);
			undistorted.H = homography;
		}
		apriltag_detection_info_t info{ &undistorted, tagSize, focal, focal, 320.5, 240.5 };
		apriltag_pose_t reference;
		double error = 0.0, otherError = 0.0;
		// enough iterations to converge: estimate_tag_pose's fixed 50 can stop 0.4 mm short on this view; the library's solver also stops at 50
		// steps but starts closer, and is within 0.1 degrees
		apriltag_pose_t other{};
		estimate_tag_pose_orthogonal_iteration(&info, &error, &reference, &otherError, &other, 2000);
		REQUIRE(other.R == nullptr); // one minimum for this view

		REQUIRE(pose["x"].get<double>() == Catch::Approx(reference.t->data[0]).margin(1e-4));
		REQUIRE(pose["y"].get<double>() == Catch::Approx(reference.t->data[1]).margin(1e-4));
		REQUIRE(pose["z"].get<double>() == Catch::Approx(reference.t->data[2]).margin(1e-4));
		for (int k = 0; k < 9; k++) REQUIRE(pose["R"][k / 3][k % 3].get<double>() == Catch::Approx(reference.R->data[k]).margin(3e-3));

		matd_destroy(reference.R);
		matd_destroy(reference.t);
		if (homography) matd_destroy(homography);
		backend.ReleaseResult(detections);
	}
}

TEST_CASE("a tag rendered at a known pose is recovered, with and without lens distortion", "[apriltag][pose]") {
	// the black border of RenderTag's 36h11 image runs from pixel edge 99.5 to 419.5: 320 pixels for the tag size
	const cv::Mat flat = RenderTag(APRILTAG_FAMILY_36H11, 3);
	const double tagSize = 0.1651, focal = 600.0, scale = tagSize / 320.0;
	const cv::Matx33d K(focal, 0, 320, 0, focal, 240, 0, 0, 1);
	cv::Matx33d R;
	cv::Rodrigues(cv::Vec3d(0.25, -0.35, 0.1), R);
	const cv::Vec3d t(0.03, -0.02, 0.7);
	// flat pixel -> the tag's plane in metres -> the camera
	const cv::Matx33d toTag(scale, 0, -259.5 * scale, 0, scale, -259.5 * scale, 0, 0, 1);
	const cv::Matx33d toCamera(R(0, 0), R(0, 1), t[0], R(1, 0), R(1, 1), t[1], R(2, 0), R(2, 1), t[2]);
	const cv::Matx33d toPinhole = K * toCamera * toTag;

	for (const std::vector<double>& distortion : { std::vector<double>{}, std::vector<double>{ -0.18, 0.04, 0.001, -0.001, 0.0 } }) {
		// each pixel of the camera picture looks up where it sees the flat image
		std::vector<cv::Point2f> pixels, straight;
		for (int y = 0; y < 480; y++)
			for (int x = 0; x < 640; x++) pixels.emplace_back(static_cast<float>(x), static_cast<float>(y));
		if (distortion.empty()) straight = pixels;
		else cv::undistortPoints(pixels, straight, K, distortion, cv::noArray(), K, cv::TermCriteria(cv::TermCriteria::COUNT + cv::TermCriteria::EPS, 40, 1e-10));
		std::vector<cv::Point2f> from;
		cv::perspectiveTransform(straight, from, cv::Mat(toPinhole.inv()));
		cv::Mat gray;
		cv::remap(flat, gray, cv::Mat(from).reshape(2, 480), cv::noArray(), cv::INTER_LINEAR, cv::BORDER_CONSTANT, cv::Scalar(255));

		auto logger = std::make_shared<Logger>("LumenCoreTests-apriltag-truth.log");
		auto source = std::make_shared<StillFrameSource>(logger, "truth-source", gray);
		CameraCalibrationResult calibration(focal, focal, 320.0, 240.0, 0.2, distortion, 640, 480);
		ApriltagDetector detector(logger, "truth-detector", calibration, tagSize, APRILTAG_BACKEND_CPU);
		REQUIRE(detector.BindSource(source));
		source->Toggle(true);
		static_cast<ISink&>(detector).Toggle(true);
		std::this_thread::sleep_for(std::chrono::milliseconds(300));
		source->Toggle(false);
		static_cast<ISink&>(detector).Toggle(false);
		const nlohmann::json result = *detector.GetLatestResult().json;
		REQUIRE(result["tags"].size() == 1);
		const nlohmann::json& pose = result["tags"][0]["pose"];
		INFO("distortion terms " << distortion.size() << ": " << pose.dump());
		// half a pixel of principal point is 0.6 mm sideways at this distance
		REQUIRE(pose["x"].get<double>() == Catch::Approx(t[0]).margin(3e-4));
		REQUIRE(pose["y"].get<double>() == Catch::Approx(t[1]).margin(3e-4));
		REQUIRE(pose["z"].get<double>() == Catch::Approx(t[2]).margin(4e-3));
		for (int k = 0; k < 9; k++) REQUIRE(pose["R"][k / 3][k % 3].get<double>() == Catch::Approx(R(k / 3, k % 3)).margin(0.02));
	}
}

#ifdef LUMEN_WITH_VULKAN_APRILTAG
TEST_CASE("a GPU asked for by an identity that is not there is refused, and each listed device has its place", "[apriltag][vulkan]") {
	ApriltagTuning tuning;
	tuning.gpuDeviceId = "no-such-gpu";
	REQUIRE_THROWS(VkApriltagBackend(640, 480, tuning));
	REQUIRE(VkApriltagBackend::ListDeviceIds().size() == VkApriltagBackend::ListDevices().size());
}

TEST_CASE("a Vulkan backend that cannot get its device throws and hands back the detector and family it had built", "[apriltag][vulkan]") {
	// the constructor builds the libapriltag detector and family before it asks for the GPU; the sanitiser build (LUMEN_SANITIZE) fails this test
	// with a leak report if they are not released on the way out
	ApriltagTuning tuning;
	tuning.gpuDevice = 9999;
	for (int attempt = 0; attempt < 3; attempt++) REQUIRE_THROWS(VkApriltagBackend(640, 480, tuning));
}
#endif

TEST_CASE("the multi-level list parses, and malformed lists are refused", "[apriltag][tuning]") {
	std::vector<ApriltagLevel> levels;
	REQUIRE(ParseApriltagLevels("", levels));
	REQUIRE(levels.empty());
	REQUIRE(ParseApriltagLevels("1:0-40;4b:40-0", levels));
	REQUIRE(levels.size() == 2);
	REQUIRE(levels[0].decimation == 1);
	REQUIRE_FALSE(levels[0].box);
	REQUIRE(levels[0].maxPixels == 40);
	REQUIRE(levels[1].decimation == 4);
	REQUIRE(levels[1].box);
	REQUIRE(levels[1].minPixels == 40);
	REQUIRE(ParseApriltagLevels("2;4;", levels));
	for (const char* bad : { "0", "9", "x", "1:40-10", "1:5", "1;2;3;4;5", ";", "1b2" }) {
		INFO(bad);
		REQUIRE_FALSE(ParseApriltagLevels(bad, levels));
		REQUIRE(levels.empty());
	}
}

TEST_CASE("the CPU backend reports every Vulkan-only option off", "[apriltag][tuning]") {
	ApriltagTuning tuning;
	tuning.hullQuad = tuning.polish = tuning.smallTagRescue = tuning.gpuRefine = tuning.gpuPolish = tuning.cpuThreshold = true;
	tuning.mode = APRILTAG_MODE_PIPELINED;
	ApriltagDetector detector(nullptr, "options-test", CameraCalibrationResult(), 0.1651, APRILTAG_BACKEND_CPU, 0, 0, tuning);
	const ApriltagTuning effective = detector.GetEffectiveTuning();
	REQUIRE_FALSE(effective.hullQuad);
	REQUIRE_FALSE(effective.polish);
	REQUIRE_FALSE(effective.smallTagRescue);
	REQUIRE_FALSE(effective.gpuRefine);
	REQUIRE_FALSE(effective.gpuPolish);
	REQUIRE_FALSE(effective.cpuThreshold);
	REQUIRE(effective.mode == APRILTAG_MODE_SYNC);
}

#ifdef LUMEN_WITH_VULKAN_APRILTAG
namespace {

// the ids the backend finds, or nullopt without a usable GPU
std::optional<std::vector<int>> VulkanIds(const cv::Mat& gray, ApriltagTuning tuning)
{
	std::unique_ptr<VkApriltagBackend> backend;
	try {
		backend = std::make_unique<VkApriltagBackend>(gray.cols, gray.rows, tuning);
	} catch (const std::exception&) {
		return std::nullopt;
	}
	zarray_t* detections = backend->Detect(gray);
	// a pipelined detector answers a call later; a tracking one needs no more than the first frame
	for (int i = 0; i < 3 && !backend->LastResultReady(); i++) detections = backend->Detect(gray);
	std::vector<int> ids;
	for (int i = 0; i < zarray_size(detections); i++) {
		apriltag_detection_t* detection;
		zarray_get(detections, i, &detection);
		ids.push_back(detection->id);
	}
	return ids;
}

// frames alternate between tags 3 and 4, and each frame's capture time says which it shows
class AlternatingTagSource : public ISource {
public:
	AlternatingTagSource(std::shared_ptr<Logger> logger, std::string id) : ISource(logger, id)
	{
		cv::cvtColor(RenderTag(APRILTAG_FAMILY_36H11, 3), m_Frames[0], cv::COLOR_GRAY2BGR);
		cv::cvtColor(RenderTag(APRILTAG_FAMILY_36H11, 4), m_Frames[1], cv::COLOR_GRAY2BGR);
	}

protected:
	void CaptureFrame() override {
		m_Count++;
		SetLatestResult(SourceResult(std::nullopt, Frame(m_Frames[m_Count % 2]), 1000 + m_Count));
		std::this_thread::sleep_for(std::chrono::milliseconds(20));
	}

private:
	cv::Mat m_Frames[2];
	uint64_t m_Count = 0;
};

}

TEST_CASE("each Vulkan option and mode still finds a clean tag", "[hitl][vulkan][apriltag][tuning]") {
	const cv::Mat image = RenderTag(APRILTAG_FAMILY_36H11, 3);
	std::vector<std::pair<std::string, ApriltagTuning>> cases;
	auto add = [&](const std::string& name, auto change) {
		ApriltagTuning tuning;
		change(tuning);
		cases.emplace_back(name, tuning);
	};
	add("hull", [](ApriltagTuning& t) { t.hullQuad = true; });
	add("polish", [](ApriltagTuning& t) { t.polish = true; });
	add("small tag rescue", [](ApriltagTuning& t) { t.smallTagRescue = true; });
	add("pipelined", [](ApriltagTuning& t) { t.mode = APRILTAG_MODE_PIPELINED; });
	add("pipelined, two deep", [](ApriltagTuning& t) { t.mode = APRILTAG_MODE_PIPELINED; t.pipelineDepth = 2; });
	add("tracking", [](ApriltagTuning& t) { t.mode = APRILTAG_MODE_TRACKING; });
	add("tracking, background", [](ApriltagTuning& t) { t.mode = APRILTAG_MODE_TRACKING; t.trackingAsync = true; });
	add("multi-level", [](ApriltagTuning& t) { t.levels = "1;4b"; });
	add("GPU refine and polish", [](ApriltagTuning& t) { t.polish = t.gpuPolish = t.gpuRefine = true; });
	add("CPU threshold", [](ApriltagTuning& t) { t.cpuThreshold = true; });
	// the first device by its identity, where the driver gives one
	if (const auto ids = VkApriltagBackend::ListDeviceIds(); !ids.empty() && !ids[0].empty())
		add("GPU by identity", [id = ids[0]](ApriltagTuning& t) { t.gpuDeviceId = id; });
	for (const auto& [name, tuning] : cases) {
		INFO(name);
		const auto ids = VulkanIds(image, tuning);
		if (!ids) SKIP("no usable Vulkan compute device");
		if (tuning.trackingAsync && ids->empty()) continue; // the background search has not delivered yet
		REQUIRE(*ids == std::vector<int>{ 3 });
	}
}

TEST_CASE("the hull option finds a tag whose border is partly covered", "[hitl][vulkan][apriltag][tuning]") {
	const cv::Mat clean = RenderTag(APRILTAG_FAMILY_36H11, 3);
	ApriltagTuning plain, hull;
	plain.quadDecimate = hull.quadDecimate = 1.0f;
	hull.hullQuad = true;
	if (!VulkanIds(clean, plain)) SKIP("no usable Vulkan compute device");
	int recovered = 0;
	for (int leg : { 50, 70, 90, 110, 130 }) {
		// a white object over one corner: the outline has five sides, and the four long ones still meet at the hidden corner
		cv::Mat covered = clean.clone();
		const std::vector<cv::Point> corner = { { 55, 55 }, { 60 + leg, 55 }, { 55, 60 + leg } };
		cv::fillConvexPoly(covered, corner, cv::Scalar(255));
		const auto without = VulkanIds(covered, plain), with = VulkanIds(covered, hull);
		REQUIRE((without && with));
		WARN("corner " << leg << ": plain " << without->size() << ", hull " << with->size());
		if (without->empty() && with->size() == 1) recovered++;
	}
	REQUIRE(recovered > 0);
}

TEST_CASE("a pipelined detector publishes each frame's tags under that frame's capture time", "[hitl][vulkan][apriltag]") {
	for (int depth : { 1, 2 }) {
		ApriltagTuning tuning;
		tuning.mode = APRILTAG_MODE_PIPELINED;
		tuning.pipelineDepth = depth;
		auto logger = std::make_shared<Logger>("LumenCoreTests-apriltag-pipelined.log");
		auto source = std::make_shared<AlternatingTagSource>(logger, "pipelined-source");
		ApriltagDetector detector(logger, "pipelined-detector", CameraCalibrationResult(), 0.1651, APRILTAG_BACKEND_VULKAN, 0, 0, tuning);
		REQUIRE(detector.BindSource(source));
		source->Toggle(true);
		static_cast<ISink&>(detector).Toggle(true);
		int checked = 0;
		for (int i = 0; i < 200 && checked < 30; i++) {
			std::this_thread::sleep_for(std::chrono::milliseconds(10));
			const SourceResult result = detector.GetLatestResult();
			if (!result.json.has_value() || (*result.json)["tags"].empty()) continue;
			const int expected = result.captureTimeUs % 2 == 0 ? 3 : 4; // 1000 + count shows m_Frames[count % 2]
			REQUIRE((*result.json)["tags"][0]["id"].get<int>() == expected);
			checked++;
		}
		source->Toggle(false);
		static_cast<ISink&>(detector).Toggle(false);
		if (detector.GetBackendKind() != APRILTAG_BACKEND_VULKAN) SKIP("no usable Vulkan compute device");
		REQUIRE(checked > 5);
	}
}

TEST_CASE("a device failure rebuilds the Vulkan detector, and repeated failures fall back to the CPU", "[hitl][vulkan][apriltag]") {
	const cv::Mat gray = RenderTag(APRILTAG_FAMILY_36H11, 3);
	if (!VulkanIds(gray, ApriltagTuning())) SKIP("no usable Vulkan compute device");
	auto run = [&](int failures) {
		auto logger = std::make_shared<Logger>("LumenCoreTests-apriltag-failure.log");
		auto source = std::make_shared<StillFrameSource>(logger, "failure-source", gray);
		ApriltagDetector detector(logger, "failure-detector", CameraCalibrationResult(), 0.1651, APRILTAG_BACKEND_VULKAN);
		VkApriltagBackend::InjectDeviceFailures(failures);
		REQUIRE(detector.BindSource(source));
		source->Toggle(true);
		static_cast<ISink&>(detector).Toggle(true);
		std::this_thread::sleep_for(std::chrono::milliseconds(1500));
		source->Toggle(false);
		static_cast<ISink&>(detector).Toggle(false);
		VkApriltagBackend::InjectDeviceFailures(0);
		const SourceResult result = detector.GetLatestResult();
		REQUIRE(result.json.has_value());
		REQUIRE((*result.json)["tags"].size() == 1);
		return detector.GetBackendKind();
	};
	REQUIRE(run(2) == APRILTAG_BACKEND_VULKAN);
	REQUIRE(run(3) == APRILTAG_BACKEND_CPU);
}

// Both backends' poses are solved by the detector from the corners, so they carry the same fields and agree with or without lens distortion.
TEST_CASE("the Vulkan backend's pose matches the CPU backend's", "[apriltag][pose][vulkan]") {
	cv::Mat flat = RenderTag(APRILTAG_FAMILY_36H11, 3);
	const std::vector<cv::Point2f> from = { { 0, 0 }, { (float)flat.cols, 0 }, { (float)flat.cols, (float)flat.rows }, { 0, (float)flat.rows } };
	const std::vector<cv::Point2f> to = { { 150, 120 }, { 470, 90 }, { 450, 400 }, { 170, 360 } };
	cv::Mat gray;
	cv::warpPerspective(flat, gray, cv::getPerspectiveTransform(from, to), cv::Size(640, 480), cv::INTER_LINEAR, cv::BORDER_CONSTANT, cv::Scalar(255));

	const double tagSize = 0.1651, focal = 600.0;
	auto poseOf = [&](ApriltagBackendKind kind, const std::vector<double>& distortion, bool& ran) {
		CameraCalibrationResult calibration(focal, focal, 320.0, 240.0, 0.2, distortion, 640, 480);
		auto logger = std::make_shared<Logger>("LumenCoreTests-apriltag-pose.log");
		auto source = std::make_shared<StillFrameSource>(logger, "pose-source", gray);
		ApriltagDetector detector(logger, "pose-detector", calibration, tagSize, kind);
		REQUIRE(detector.BindSource(source));
		source->Toggle(true);
		static_cast<ISink&>(detector).Toggle(true);
		std::this_thread::sleep_for(std::chrono::milliseconds(1500));
		source->Toggle(false);
		static_cast<ISink&>(detector).Toggle(false);
		ran = detector.GetBackendKind() == kind && detector.GetBackendName().find("starting") == std::string::npos;
		nlohmann::json result = *detector.GetLatestResult().json;
		REQUIRE(result["tags"].size() == 1);
		return result["tags"][0];
	};

	for (const std::vector<double>& distortion : { std::vector<double>{}, std::vector<double>{ -0.18, 0.04, 0.0, 0.0, 0.0 } }) {
		INFO("distortion coefficients: " << distortion.size());
		bool cpuRan = false, vkRan = false;
		const nlohmann::json cpu = poseOf(APRILTAG_BACKEND_CPU, distortion, cpuRan);
		const nlohmann::json vk = poseOf(APRILTAG_BACKEND_VULKAN, distortion, vkRan);
		if (!vkRan || vk["pose"].is_null()) SKIP("no usable Vulkan compute device");
		REQUIRE(vk.contains("pose"));
		REQUIRE(vk.contains("reprojErr"));
		REQUIRE(vk.contains("poseAmbiguity"));
		REQUIRE(vk.contains("altPose") == cpu.contains("altPose"));
		// the corners differ by a fraction of a pixel (about 0.5 mm here)
		for (const char* axis : { "x", "y", "z" }) {
			REQUIRE(vk["pose"][axis].get<double>() == Catch::Approx(cpu["pose"][axis].get<double>()).margin(0.005));
		}
	}
}
#endif

namespace {

// a large busy frame every millisecond: far more than the CPU detector can keep up with
class FloodSource : public ISource {
public:
	FloodSource(std::shared_ptr<Logger> logger, std::string id) : ISource(logger, id), m_Frame(1440, 2560, CV_8UC1)
	{
		cv::randu(m_Frame, 0, 255);
	}

protected:
	void CaptureFrame() override {
		SetLatestResult(SourceResult(std::nullopt, Frame(m_Frame), ++m_Count));
		std::this_thread::sleep_for(std::chrono::milliseconds(1));
	}

private:
	cv::Mat m_Frame;
	uint64_t m_Count = 0;
};

}

// std::recursive_mutex is not fair. The starvation this guards against showed on an arm64 board; x86 hosts rarely reproduce it.
TEST_CASE("an AprilTag detector that cannot keep up still answers for its calibration", "[apriltag][tuning]") {
	auto logger = std::make_shared<Logger>("LumenCoreTests-apriltag-overload.log");
	auto source = std::make_shared<FloodSource>(logger, "flood-source");
	ApriltagTuning tuning;
	tuning.nthreads = 1;
	ApriltagDetector detector(logger, "overloaded-detector", CameraCalibrationResult(), 0.1651, APRILTAG_BACKEND_CPU, 0, 0, tuning);
	REQUIRE(detector.BindSource(source));
	source->Toggle(true);
	static_cast<ISink&>(detector).Toggle(true);
	std::this_thread::sleep_for(std::chrono::milliseconds(500));

	double worstSeconds = 0.0;
	for (int i = 0; i < 10; i++) {
		const auto before = std::chrono::steady_clock::now();
		detector.SetCalibration(CameraCalibrationResult());
		REQUIRE_FALSE(detector.HasCalibration());
		worstSeconds = std::max(worstSeconds, std::chrono::duration<double>(std::chrono::steady_clock::now() - before).count());
	}
	source->Toggle(false);
	static_cast<ISink&>(detector).Toggle(false);
	// a frame here takes tens to hundreds of milliseconds, and each call waits for at most the one in progress
	REQUIRE(worstSeconds < 2.0);
}
