#include <catch2/catch_test_macros.hpp>
#include "SgbmStereoBackend.h"
#include <opencv2/opencv.hpp>
#include <algorithm>

// SgbmStereoBackend disparity against a synthetic pair with a known horizontal shift.
TEST_CASE("SgbmStereoBackend recovers a known synthetic disparity", "[stereo][sgbm]") {
	const int W = 640, H = 384;
	const int SHIFT = 32; // known synthetic horizontal disparity, in pixels

	// Blocky texture: per-pixel noise gives StereoSGBM nothing to lock onto.
	const int texelSize = 8; // each coarse cell becomes an 8x8 block of identical pixels
	cv::Mat coarse((H + texelSize - 1) / texelSize, (W + SHIFT + texelSize - 1) / texelSize, CV_8UC1);
	cv::randu(coarse, 0, 255);
	cv::Mat base;
	cv::resize(coarse, base, cv::Size(W + SHIFT, H), 0, 0, cv::INTER_NEAREST);
	cv::Mat left = base(cv::Rect(SHIFT, 0, W, H)).clone();
	cv::Mat right = base(cv::Rect(0, 0, W, H)).clone();

	// Search range tightly brackets the known shift.
	SgbmStereoBackend backend(/*blockW*/16, /*blockH*/16, /*minDisparity*/16, /*numDisparities*/32);
	REQUIRE(backend.Name() == "sgbm");

	std::vector<float> disparity;
	int cols = 0, rows = 0;
	REQUIRE(backend.Compute(left, right, disparity, cols, rows));
	REQUIRE(!disparity.empty());

	std::vector<float> validDisparities;
	validDisparities.reserve(disparity.size());
	for (float d : disparity) if (d != STEREO_DISPARITY_INVALID) validDisparities.push_back(d);
	REQUIRE(validDisparities.size() > disparity.size() / 2); // most blocks should resolve on pure texture

	// Median rather than mean, as outlier blocks skew the mean.
	std::nth_element(validDisparities.begin(), validDisparities.begin() + validDisparities.size() / 2, validDisparities.end());
	float medianDisparity = validDisparities[validDisparities.size() / 2];
	REQUIRE(medianDisparity > SHIFT - 5);
	REQUIRE(medianDisparity < SHIFT + 5);
}

// The half-resolution default must find the same disparity as full resolution, in full-resolution pixels.
TEST_CASE("SgbmStereoBackend at half resolution agrees with full resolution", "[stereo][sgbm]") {
	const int W = 640, H = 384;
	const int SHIFT = 32;
	const int texelSize = 8;
	cv::Mat coarse((H + texelSize - 1) / texelSize, (W + SHIFT + texelSize - 1) / texelSize, CV_8UC1);
	cv::randu(coarse, 0, 255);
	cv::Mat base;
	cv::resize(coarse, base, cv::Size(W + SHIFT, H), 0, 0, cv::INTER_NEAREST);
	cv::Mat left = base(cv::Rect(SHIFT, 0, W, H)).clone();
	cv::Mat right = base(cv::Rect(0, 0, W, H)).clone();

	auto median = [&](int downscale) {
		SgbmStereoBackend backend(16, 16, 16, 32, downscale);
		std::vector<float> disparity;
		int cols = 0, rows = 0;
		REQUIRE(backend.Compute(left, right, disparity, cols, rows));
		REQUIRE(cols == W / 16);
		REQUIRE(rows == H / 16);
		std::vector<float> valid;
		for (float d : disparity) if (d != STEREO_DISPARITY_INVALID) valid.push_back(d);
		REQUIRE(valid.size() > disparity.size() / 2);
		std::nth_element(valid.begin(), valid.begin() + valid.size() / 2, valid.end());
		return valid[valid.size() / 2];
	};
	const float full = median(1);
	const float half = median(2);
	REQUIRE(half > SHIFT - 5);
	REQUIRE(half < SHIFT + 5);
	REQUIRE(std::abs(half - full) < 2.0f);
}

// Matching in parallel tiles must give the same picture as one match (apart from the paths SGBM aggregates across a seam).
TEST_CASE("SgbmStereoBackend in tiles agrees with the whole-picture match", "[stereo][sgbm]") {
	const int W = 640, H = 384;
	const int SHIFT = 32;
	const int texelSize = 8;
	cv::Mat coarse((H + texelSize - 1) / texelSize, (W + SHIFT + texelSize - 1) / texelSize, CV_8UC1);
	cv::randu(coarse, 0, 255);
	cv::Mat base;
	cv::resize(coarse, base, cv::Size(W + SHIFT, H), 0, 0, cv::INTER_NEAREST);
	cv::Mat left = base(cv::Rect(SHIFT, 0, W, H)).clone();
	cv::Mat right = base(cv::Rect(0, 0, W, H)).clone();

	auto run = [&](int tilesX, int tilesY) {
		SgbmStereoBackend backend(16, 16, 16, 32, 2, tilesX, tilesY);
		std::vector<float> disparity;
		int cols = 0, rows = 0;
		REQUIRE(backend.Compute(left, right, disparity, cols, rows));
		REQUIRE(cols == W / 16);
		REQUIRE(rows == H / 16);
		return disparity;
	};
	const std::vector<float> whole = run(1, 1);

	for (auto [tx, ty] : {std::pair{2, 2}, std::pair{3, 2}, std::pair{4, 1}}) {
		CAPTURE(tx, ty);
		const std::vector<float> tiled = run(tx, ty);
		REQUIRE(tiled.size() == whole.size());
		// the output grid is 16 px blocks; a tile seam falls every cols / tx blocks. Blocks within 3 of a seam may differ (SGBM's paths do not cross it),
		// everything else has to match.
		const int cols = W / 16;
		auto nearSeam = [&](size_t i) {
			const int c = (int)(i % cols);
			for (int k = 1; k < tx; ++k) if (std::abs(c - cols * k / tx) <= 3) return true;
			return false;
		};
		int bothValid = 0, wholeValid = 0, farBoth = 0, farAgree = 0;
		std::vector<float> valid;
		for (size_t i = 0; i < whole.size(); ++i) {
			if (whole[i] != STEREO_DISPARITY_INVALID) ++wholeValid;
			if (tiled[i] != STEREO_DISPARITY_INVALID) valid.push_back(tiled[i]);
			if (whole[i] == STEREO_DISPARITY_INVALID || tiled[i] == STEREO_DISPARITY_INVALID) continue;
			++bothValid;
			if (nearSeam(i)) continue;
			++farBoth;
			if (std::abs(whole[i] - tiled[i]) < 1.0f) ++farAgree;
		}
		REQUIRE(wholeValid > 0);
		INFO("blocks valid in the whole match " << wholeValid << ", in both " << bothValid << "; away from seams " << farBoth << " of which agree " << farAgree);
		// tiling must not lose blocks, and away from the seams the two must agree
		REQUIRE(bothValid >= wholeValid * 9 / 10);
		REQUIRE(farAgree >= farBoth * 97 / 100);
		REQUIRE(!valid.empty());
		std::nth_element(valid.begin(), valid.begin() + valid.size() / 2, valid.end());
		REQUIRE(std::abs(valid[valid.size() / 2] - SHIFT) < 5.0f);
	}
}

// A tile count of zero or far too many is clamped, and a picture too small to tile is matched whole rather than failing.
TEST_CASE("SgbmStereoBackend clamps its tile counts", "[stereo][sgbm]") {
	cv::Mat noise(96, 160, CV_8UC1);
	cv::randu(noise, 0, 255);
	cv::Mat left = noise.clone(), right = noise.clone();
	for (auto [tx, ty] : {std::pair{0, 0}, std::pair{-3, 7}, std::pair{100, 100}}) {
		CAPTURE(tx, ty);
		SgbmStereoBackend backend(16, 16, 0, 16, 2, tx, ty);
		std::vector<float> disparity;
		int cols = 0, rows = 0;
		REQUIRE(backend.Compute(left, right, disparity, cols, rows));
		REQUIRE(cols == 10);
		REQUIRE(rows == 6);
	}
}

// Not run by default: how long one frame takes at a realistic size for each tile grid (LumenCoreTests "[.bench-sgbm]"). The times depend on the machine.
TEST_CASE("SgbmStereoBackend tile timing", "[.bench-sgbm]") {
	const int W = 1280, H = 720, SHIFT = 40;
	cv::Mat coarse((H + 7) / 8, (W + SHIFT + 7) / 8, CV_8UC1);
	cv::randu(coarse, 0, 255);
	cv::Mat base;
	cv::resize(coarse, base, cv::Size(W + SHIFT, H), 0, 0, cv::INTER_NEAREST);
	cv::Mat left = base(cv::Rect(SHIFT, 0, W, H)).clone(), right = base(cv::Rect(0, 0, W, H)).clone();
	for (auto [tx, ty] : {std::pair{1, 1}, std::pair{2, 2}, std::pair{4, 2}, std::pair{4, 4}}) {
		SgbmStereoBackend backend(16, 16, 16, 64, 2, tx, ty);
		std::vector<float> disparity;
		int cols = 0, rows = 0;
		backend.Compute(left, right, disparity, cols, rows); // warm-up
		std::vector<double> ms;
		for (int i = 0; i < 20; ++i) {
			const int64_t t0 = cv::getTickCount();
			backend.Compute(left, right, disparity, cols, rows);
			ms.push_back((cv::getTickCount() - t0) * 1000.0 / cv::getTickFrequency());
		}
		std::sort(ms.begin(), ms.end());
		printf("sgbm %dx%d tiles: median %.2f ms (best %.2f), %d threads\n", tx, ty, ms[ms.size() / 2], ms.front(), cv::getNumThreads());
	}
}
