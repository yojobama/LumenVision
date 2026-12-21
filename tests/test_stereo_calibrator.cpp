#include <catch2/catch_test_macros.hpp>
#include <catch2/matchers/catch_matchers_floating_point.hpp>
#include "StereoCalibrator.h"
#include "StageProfile.h"
#include "calibration_synthetic.h"

using namespace synthetic;

namespace {

constexpr double kBaseline = 0.06;

struct StereoRig {
	std::shared_ptr<Logger> logger = std::make_shared<Logger>("LumenCoreTests-stereo-calibrator.log");
	std::atomic<uint64_t> clock{1000};
	std::shared_ptr<FrameSource> left = std::make_shared<FrameSource>(logger, "left", &clock);
	std::shared_ptr<FrameSource> right = std::make_shared<FrameSource>(logger, "right", &clock);
	std::shared_ptr<StereoCalibrator> calibrator = std::make_shared<StereoCalibrator>(logger, "stereo-cal");

	StereoRig() {
		REQUIRE(calibrator->BindSource(left));
		REQUIRE(calibrator->BindSource(right));
		calibrator->SetStereoRoles("left", "right");
		left->Toggle(true);
		right->Toggle(true);
		calibrator->ISink::Toggle(true);
	}
	~StereoRig() {
		calibrator->ISink::Toggle(false);
		left->Toggle(false);
		right->Toggle(false);
	}

	// The right camera sits kBaseline to the right of the left one, so the board is kBaseline further left in its frame.
	bool ShowPoseAndSave(int i) {
		cv::Vec3d rvec, t;
		Pose(i, rvec, t);
		clock += 40000; // a fresh shared capture time for this pose
		left->SetFrame(RenderBoard(rvec, t));
		right->SetFrame(RenderBoard(rvec, t - cv::Vec3d(kBaseline, 0, 0)));
		left->WaitForFrames(3);
		right->WaitForFrames(3);
		return calibrator->SaveStereoDetection();
	}
};

}

TEST_CASE("StereoCalibrator saves nothing until both eyes see the board", "[calibration][stereo]") {
	StereoRig rig;
	rig.left->SetFrame(cv::Mat(kHeight, kWidth, CV_8UC1, cv::Scalar(128)));
	rig.right->SetFrame(cv::Mat(kHeight, kWidth, CV_8UC1, cv::Scalar(128)));
	rig.left->WaitForFrames(3);
	rig.right->WaitForFrames(3);

	REQUIRE_FALSE(rig.calibrator->SaveStereoDetection());
	REQUIRE(rig.calibrator->GetPairCount() == 0);
}

TEST_CASE("StereoCalibrator rejects a ChArUco board", "[calibration][stereo]") {
	auto logger = std::make_shared<Logger>("LumenCoreTests-stereo-calibrator.log");
	StereoCalibrationBoardConfig config;
	config.type = BOARD_CHARUCO;
	REQUIRE_THROWS(StereoCalibrator(logger, "bad", config));
}

TEST_CASE("StereoCalibrator refuses to calibrate from fewer than eight pairs", "[calibration][stereo]") {
	StereoRig rig;
	for (int i = 0; i < 7; i++) REQUIRE(rig.ShowPoseAndSave(i));
	REQUIRE(rig.calibrator->GetPairCount() == 7);
	REQUIRE_THROWS(rig.calibrator->RunCalibration());
}

TEST_CASE("StereoCalibrator recovers the baseline of a synthetic stereo pair", "[calibration][stereo]") {
	StereoRig rig;
	for (int i = 0; i < 15; i++) REQUIRE(rig.ShowPoseAndSave(i));
	REQUIRE(rig.calibrator->GetPairCorners(0, "left").size() == static_cast<size_t>(kCols * kRows * 2));
	REQUIRE(rig.calibrator->GetPairCorners(0, "centre").empty());

	StereoCalibrationResult result = rig.calibrator->RunCalibration();

	REQUIRE_THAT(result.baselineMeters, Catch::Matchers::WithinRel(kBaseline, 0.05));
	REQUIRE_THAT(result.left.fx, Catch::Matchers::WithinRel(kFocal, 0.05));
	REQUIRE(result.epipolarRms < 0.5);
	REQUIRE(result.imageWidth == kWidth);
	REQUIRE(result.Q.size() == 16);
}

// Live detection runs on a shrunken copy of the picture (these frames are 1280 wide, the detection width is 800); the pair that is saved is refined at full
// resolution, so its corners must still match the true projection of the board to a fraction of a pixel.
TEST_CASE("StereoCalibrator's saved corners are sub-pixel accurate although detection is shrunken", "[calibration][stereo]") {
	static_assert(synthetic::kWidth > StereoCalibrator::kDetectWidth, "the test needs a picture wider than the detection width");
	StereoRig rig;
	REQUIRE(rig.ShowPoseAndSave(3));

	cv::Vec3d rvec, t;
	Pose(3, rvec, t);
	std::vector<cv::Point3f> board;
	for (int i = 0; i < kRows; i++)
		for (int j = 0; j < kCols; j++) board.emplace_back(static_cast<float>(j * kSquare), static_cast<float>(i * kSquare), 0.0f);

	auto worstError = [&](const std::string& eye, const cv::Vec3d& shift) {
		std::vector<cv::Point2f> truth;
		cv::projectPoints(board, rvec, t + shift, cv::Mat(Intrinsics()), cv::noArray(), truth);
		const std::vector<double> saved = rig.calibrator->GetPairCorners(0, eye);
		REQUIRE(saved.size() == truth.size() * 2);
		double worst = 0;
		for (const cv::Point2f& want : truth) { // the detector may number the corners from either end of the board: match by nearest
			double nearest = 1e9;
			for (size_t k = 0; k < saved.size(); k += 2) nearest = std::min(nearest, std::hypot(saved[k] - want.x, saved[k + 1] - want.y));
			worst = std::max(worst, nearest);
		}
		return worst;
	};
	// corner positions in a rendered image sit at pixel centres: OpenCV's projection is in the same convention up to half a pixel
	REQUIRE(worstError("left", cv::Vec3d(0, 0, 0)) < 0.75);
	REQUIRE(worstError("right", cv::Vec3d(-kBaseline, 0, 0)) < 0.75);
}

// Not run by default ("[.bench-stereo-calibrator]"): what one live pair costs at 1920x1080 per eye, as the calibrator now does it (its own "detect" and
// "preview" timers) against detecting at full resolution with sub-pixel refinement, one eye after the other, which is what it used to do on every frame.
TEST_CASE("StereoCalibrator live pair timing at 1080p", "[.bench-stereo-calibrator]") {
	StereoRig rig;
	cv::Vec3d rvec, t;
	Pose(3, rvec, t);
	cv::Mat left, right;
	cv::resize(RenderBoard(rvec, t), left, cv::Size(1920, 1080), 0, 0, cv::INTER_LINEAR);
	cv::resize(RenderBoard(rvec, t - cv::Vec3d(kBaseline, 0, 0)), right, cv::Size(1920, 1080), 0, 0, cv::INTER_LINEAR);

	auto fullResolution = [&](const cv::Mat& gray) {
		std::vector<cv::Point2f> corners;
		const bool found = cv::findChessboardCorners(gray, cv::Size(kCols, kRows), corners,
			cv::CALIB_CB_ADAPTIVE_THRESH | cv::CALIB_CB_NORMALIZE_IMAGE | cv::CALIB_CB_FAST_CHECK);
		if (found) cv::cornerSubPix(gray, corners, cv::Size(11, 11), cv::Size(-1, -1), cv::TermCriteria(cv::TermCriteria::EPS + cv::TermCriteria::COUNT, 30, 0.1));
		return found;
	};
	std::vector<double> oldMs;
	for (int i = 0; i < 15; ++i) {
		const int64_t t0 = cv::getTickCount();
		fullResolution(left);
		fullResolution(right);
		oldMs.push_back((cv::getTickCount() - t0) * 1000.0 / cv::getTickFrequency());
	}
	std::sort(oldMs.begin(), oldMs.end());

	NodeProfiles::For("stereo-cal")->Reset();
	for (int i = 0; i < 20; ++i) {
		rig.clock += 40000;
		rig.left->SetFrame(left);
		rig.right->SetFrame(right);
		rig.left->WaitForFrames(2);
		rig.right->WaitForFrames(2);
	}
	printf("previous per-pair detection (full resolution, both eyes in turn): median %.1f ms\n", oldMs[oldMs.size() / 2]);
	for (const auto& stat : NodeProfiles::For("stereo-cal")->Snapshot())
		if (stat.name == "detect" || stat.name == "preview") printf("now: %-8s mean %.1f ms, p95 %.1f ms (%llu pairs)\n", stat.name.c_str(), stat.meanUs / 1000.0, stat.p95Us / 1000.0, (unsigned long long)stat.count);
	const int64_t t0 = cv::getTickCount();
	rig.calibrator->SaveStereoDetection();
	printf("now: saving a pair (full-resolution refinement of both eyes) %.1f ms\n", (cv::getTickCount() - t0) * 1000.0 / cv::getTickFrequency());
}
