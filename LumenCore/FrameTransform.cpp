#include "FrameTransform.h"
#include <opencv2/core.hpp>
#include <algorithm>
#include <utility>

namespace {

int NormalisedRotation(int rotation)
{
	int r = rotation % 360;
	if (r < 0) r += 360;
	return (r / 90) * 90;
}

// The pixel operations a transform is built from, applied to a calibration: each moves the principal point, focal lengths and tangential
// distortion terms the way the pixels (or axes) move.
struct CalibrationOps
{
	CameraCalibrationResult out;
	double width, height;

	explicit CalibrationOps(const CameraCalibrationResult& calibration)
		: out(calibration), width(calibration.imageWidth), height(calibration.imageHeight) {}

	// distortion terms: transposing swaps p1/p2, a horizontal mirror negates p2, a vertical mirror negates p1
	void Tangential(bool swap, bool negateP1, bool negateP2)
	{
		if (out.distCoeffs.size() < 4) return;
		if (swap) std::swap(out.distCoeffs[2], out.distCoeffs[3]);
		if (negateP1) out.distCoeffs[2] = -out.distCoeffs[2];
		if (negateP2) out.distCoeffs[3] = -out.distCoeffs[3];
	}
	void Transpose()
	{
		std::swap(out.cx, out.cy);
		std::swap(out.fx, out.fy);
		std::swap(width, height);
		Tangential(true, false, false);
	}
	void MirrorHorizontal()
	{
		out.cx = width - 1.0 - out.cx;
		Tangential(false, false, true);
	}
	void MirrorVertical()
	{
		out.cy = height - 1.0 - out.cy;
		Tangential(false, true, false);
	}
	CameraCalibrationResult Finish()
	{
		out.imageWidth = static_cast<int>(width);
		out.imageHeight = static_cast<int>(height);
		return out;
	}
};

}

cv::Rect FrameTransform::EffectiveCrop(cv::Size input) const
{
	cv::Rect whole(0, 0, input.width, input.height);
	if (cropWidth <= 0 || cropHeight <= 0) return whole;
	// a crop that misses the picture (set for one camera mode, then the mode was lowered) is ignored, so the frames still turn and mirror, and
	// OutputSize()/TransformCalibration() describe the frames that are actually published
	const cv::Rect crop = cv::Rect(cropX, cropY, cropWidth, cropHeight) & whole;
	return crop.empty() ? whole : crop;
}

cv::Size FrameTransform::OutputSize(cv::Size input) const
{
	cv::Size cropped = EffectiveCrop(input).size();
	const int r = NormalisedRotation(rotation);
	return (r == 90 || r == 270) ? cv::Size(cropped.height, cropped.width) : cropped;
}

cv::Mat FrameTransform::Apply(const cv::Mat& input, bool& viewOfInput) const
{
	viewOfInput = true;
	cv::Mat out = input;
	const cv::Rect crop = EffectiveCrop(input.size());
	if (crop.empty()) return out;
	if (crop.size() != input.size()) {
		// downstream detectors read frames as one contiguous buffer, which a cropped view is not
		out = input(crop).clone();
		viewOfInput = false;
	}

	switch (NormalisedRotation(rotation)) {
	case 90: { cv::Mat rotated; cv::rotate(out, rotated, cv::ROTATE_90_CLOCKWISE); out = rotated; viewOfInput = false; break; }
	case 180: { cv::Mat rotated; cv::rotate(out, rotated, cv::ROTATE_180); out = rotated; viewOfInput = false; break; }
	case 270: { cv::Mat rotated; cv::rotate(out, rotated, cv::ROTATE_90_COUNTERCLOCKWISE); out = rotated; viewOfInput = false; break; }
	default: break;
	}

	if (flipHorizontal || flipVertical) {
		cv::Mat flipped;
		cv::flip(out, flipped, flipHorizontal && flipVertical ? -1 : (flipHorizontal ? 1 : 0));
		out = flipped;
		viewOfInput = false;
	}
	return out;
}

CameraCalibrationResult TransformCalibration(const CameraCalibrationResult& calibration, const FrameTransform& transform)
{
	if (transform.IsIdentity() || calibration.imageWidth <= 0 || calibration.imageHeight <= 0) return calibration;

	CalibrationOps ops(calibration);

	// crop first: the principal point moves with the pixels
	const cv::Rect crop = transform.EffectiveCrop(cv::Size(calibration.imageWidth, calibration.imageHeight));
	ops.out.cx -= crop.x;
	ops.out.cy -= crop.y;
	ops.width = crop.width;
	ops.height = crop.height;

	// a clockwise quarter turn is a transpose then a horizontal mirror; the counter-clockwise one a transpose then a vertical mirror
	switch (NormalisedRotation(transform.rotation)) {
	case 90: ops.Transpose(); ops.MirrorHorizontal(); break;
	case 180: ops.MirrorHorizontal(); ops.MirrorVertical(); break;
	case 270: ops.Transpose(); ops.MirrorVertical(); break;
	default: break;
	}
	if (transform.flipHorizontal) ops.MirrorHorizontal();
	if (transform.flipVertical) ops.MirrorVertical();
	return ops.Finish();
}

CameraCalibrationResult InverseTransformCalibration(const CameraCalibrationResult& calibration, const FrameTransform& transform, int nativeWidth, int nativeHeight)
{
	if (transform.IsIdentity() || calibration.imageWidth <= 0 || calibration.imageHeight <= 0 || nativeWidth <= 0 || nativeHeight <= 0) return calibration;

	CalibrationOps ops(calibration);

	// undo the steps in the opposite order; a mirror undoes itself, a transpose too, and a quarter turn is (transpose, mirror) so its inverse is (mirror, transpose)
	if (transform.flipVertical) ops.MirrorVertical();
	if (transform.flipHorizontal) ops.MirrorHorizontal();
	switch (NormalisedRotation(transform.rotation)) {
	case 90: ops.MirrorHorizontal(); ops.Transpose(); break;
	case 180: ops.MirrorVertical(); ops.MirrorHorizontal(); break;
	case 270: ops.MirrorVertical(); ops.Transpose(); break;
	default: break;
	}

	// the crop was taken from the camera's own frame, so the principal point moves back by its offset
	const cv::Rect crop = transform.EffectiveCrop(cv::Size(nativeWidth, nativeHeight));
	ops.out.cx += crop.x;
	ops.out.cy += crop.y;
	ops.width = nativeWidth;
	ops.height = nativeHeight;
	return ops.Finish();
}
