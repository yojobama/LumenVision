#pragma once
#include "IStereoDepthBackend.h"

// cv::StereoSGBM, block-averaged onto the same cols x rows grid as the other stereo backends.
// Depends only on OpenCV, so it is always compiled in.
class SgbmStereoBackend : public IStereoDepthBackend {
public:
	// numDisparities must be a positive multiple of 16 (cv::StereoSGBM's own requirement).
	// downscale 2 matches at half resolution (about 8x less work; the result is averaged onto blocks of 16x16 or so anyway) and scales the
	// disparities back up; it needs an even block size and otherwise falls back to full resolution (1).
	//
	// tilesX x tilesY > 1 matches the picture in tiles, all of them every frame and in parallel (each with its own matcher). A tile is matched together with the
	// columns to its left that its disparity search reaches into (and a few rows above and below), so only the paths SGBM aggregates across a seam differ from the
	// untiled result. It shortens the time for a frame on a many-core board and shrinks each matcher's working memory; it does not cut the total work (the overlap
	// adds a little). 1 x 1 is the plain whole-picture match.
	SgbmStereoBackend(int blockW, int blockH, int minDisparity, int numDisparities, int downscale = 2, int tilesX = 1, int tilesY = 1);

	bool Compute(const cv::Mat& rectLeft, const cv::Mat& rectRight,
		std::vector<float>& disparityOut, int& cols, int& rows) override;

	std::string Name() const override { return "sgbm"; }
	int BlockW() const override { return m_BlockW; }
	int BlockH() const override { return m_BlockH; }

private:
	int m_BlockW, m_BlockH;
	int m_MinDisparity, m_NumDisparities; // as given, in full-resolution pixels
	int m_SearchNumDisparities = 16; // what the matcher searches, in the matched image's own pixels
	int m_Downscale;
	int m_SearchMinDisparity;             // what SGBM actually searches: the above divided by m_Downscale
	int m_TilesX = 1, m_TilesY = 1;
	std::vector<cv::Ptr<cv::StereoSGBM>> m_Matchers; // one per tile (a matcher is not safe to share between threads); a single one for the whole-picture match
};
