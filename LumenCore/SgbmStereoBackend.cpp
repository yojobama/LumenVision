#include "SgbmStereoBackend.h"
#include <algorithm>

SgbmStereoBackend::SgbmStereoBackend(int blockW, int blockH, int minDisparity, int numDisparities, int downscale, int tilesX, int tilesY)
	: m_BlockW(blockW), m_BlockH(blockH), m_MinDisparity(minDisparity), m_NumDisparities(numDisparities)
{
	// numDisparities is rounded up to a multiple of 16 rather than rejected
	if (m_NumDisparities % 16 != 0) m_NumDisparities += 16 - (m_NumDisparities % 16);
	if (m_NumDisparities < 16) m_NumDisparities = 16;

	m_Downscale = (downscale == 2 && blockW % 2 == 0 && blockH % 2 == 0) ? 2 : 1;
	// the search range in the matched image's own pixels
	m_SearchMinDisparity = m_MinDisparity / m_Downscale;
	int searchNumDisparities = (m_NumDisparities + m_Downscale - 1) / m_Downscale;
	if (searchNumDisparities % 16 != 0) searchNumDisparities += 16 - (searchNumDisparities % 16);
	if (searchNumDisparities < 16) searchNumDisparities = 16;
	m_SearchNumDisparities = searchNumDisparities;

	m_TilesX = std::clamp(tilesX, 1, 8);
	m_TilesY = std::clamp(tilesY, 1, 8);

	// blockSize must be odd for SGBM; block_w/h here describe the OUTPUT aggregation grid, not
	// SGBM's own matching window, so a small fixed window is used regardless of block_w/h.
	const int sadWindowSize = 5;
	for (int i = 0; i < m_TilesX * m_TilesY; ++i) {
		m_Matchers.push_back(cv::StereoSGBM::create(
			m_SearchMinDisparity, searchNumDisparities, sadWindowSize,
			8 * 1 * sadWindowSize * sadWindowSize,
			32 * 1 * sadWindowSize * sadWindowSize,
			1, 63, 10, 100, 32,
			cv::StereoSGBM::MODE_SGBM_3WAY));
	}
}

bool SgbmStereoBackend::Compute(const cv::Mat& rectLeft, const cv::Mat& rectRight,
	std::vector<float>& disparityOut, int& cols, int& rows)
{
	if (rectLeft.empty() || rectRight.empty() || rectLeft.size() != rectRight.size()) return false;
	// A picture no wider than the disparity search range has nothing to match (a narrow valid region after rectifying, with a near minimum depth):
	// cv::StereoSGBM does not check and sizes its buffers from a negative width, which asks the allocator for 2^64 bytes.
	const int matchedWidth = m_Downscale == 2 ? rectLeft.cols / 2 : rectLeft.cols;
	if (matchedWidth <= m_SearchMinDisparity + m_SearchNumDisparities) return false;

	cv::Mat rawDisparity; // CV_16S, fixed-point: real disparity = raw / 16.0, in the matched image's pixels
	cv::Mat matchedLeft = rectLeft, matchedRight = rectRight;
	if (m_Downscale == 2) {
		cv::resize(rectLeft, matchedLeft, cv::Size(), 0.5, 0.5, cv::INTER_AREA);
		cv::resize(rectRight, matchedRight, cv::Size(), 0.5, 0.5, cv::INTER_AREA);
	}

	// tiles no smaller than 64 x 32 matched pixels: a smaller one is mostly its own overlap
	const int tilesX = std::max(1, std::min(m_TilesX, matchedLeft.cols / 64));
	const int tilesY = std::max(1, std::min(m_TilesY, matchedLeft.rows / 32));
	if (tilesX == 1 && tilesY == 1) {
		m_Matchers[0]->compute(matchedLeft, matchedRight, rawDisparity);
	} else {
		const int reach = m_SearchMinDisparity + m_SearchNumDisparities; // how far left of a pixel its matches can be
		const int rowMargin = 16;                                        // rows above and below that the aggregation paths bring into a tile
		const int invalidRaw = (m_SearchMinDisparity - 1) * 16;
		rawDisparity = cv::Mat(matchedLeft.size(), CV_16S, cv::Scalar(invalidRaw));
		cv::parallel_for_(cv::Range(0, tilesX * tilesY), [&](const cv::Range& range) {
			for (int t = range.start; t < range.end; ++t) {
				const int tx = t % tilesX, ty = t / tilesX;
				const int x0 = matchedLeft.cols * tx / tilesX, x1 = matchedLeft.cols * (tx + 1) / tilesX;
				const int y0 = matchedLeft.rows * ty / tilesY, y1 = matchedLeft.rows * (ty + 1) / tilesY;
				const int cx0 = std::max(0, x0 - reach);
				const int cy0 = std::max(0, y0 - rowMargin), cy1 = std::min(matchedLeft.rows, y1 + rowMargin);
				if (x1 - cx0 <= reach) continue; // a crop no wider than the search range has nothing to match (see the guard above)
				const cv::Rect crop(cx0, cy0, x1 - cx0, cy1 - cy0);
				cv::Mat tileDisparity;
				m_Matchers[t]->compute(matchedLeft(crop), matchedRight(crop), tileDisparity);
				const cv::Rect own(x0 - cx0, y0 - cy0, x1 - x0, y1 - y0); // the part of the crop this tile owns
				tileDisparity(own).copyTo(rawDisparity(cv::Rect(x0, y0, x1 - x0, y1 - y0)));
			}
		});
	}

	cols = rectLeft.cols / m_BlockW;
	rows = rectLeft.rows / m_BlockH;
	// a block covers blockW x blockH full-resolution pixels, so blockW/2 x blockH/2 of the half-resolution disparity map, whose
	// values are half of the full-resolution ones
	const int matchedBlockW = m_BlockW / m_Downscale, matchedBlockH = m_BlockH / m_Downscale;
	disparityOut.assign((size_t)cols * rows, STEREO_DISPARITY_INVALID);

	// OpenCV marks an unmatched pixel with (minDisparity - 1) * 16 (see StereoSGBM docs); a
	// pixel at or below that fixed-point value never contributes to its block's average.
	const int invalidRawCeiling = (m_SearchMinDisparity - 1) * 16;

	std::vector<int> validCount((size_t)cols * rows, 0);
	std::vector<double> sum((size_t)cols * rows, 0.0);

	for (int by = 0; by < rows; ++by) {
		for (int bx = 0; bx < cols; ++bx) {
			int y0 = by * matchedBlockH, y1 = std::min(y0 + matchedBlockH, rawDisparity.rows);
			int x0 = bx * matchedBlockW, x1 = std::min(x0 + matchedBlockW, rawDisparity.cols);
			int idx = by * cols + bx;
			for (int y = y0; y < y1; ++y) {
				const int16_t* row = rawDisparity.ptr<int16_t>(y);
				for (int x = x0; x < x1; ++x) {
					int raw = row[x];
					if (raw <= invalidRawCeiling) continue;
					sum[idx] += raw / 16.0;
					validCount[idx]++;
				}
			}
		}
	}

	for (size_t idx = 0; idx < sum.size(); ++idx) {
		if (validCount[idx] > 0) disparityOut[idx] = (float)(sum[idx] / validCount[idx] * m_Downscale);
	}

	return true;
}
