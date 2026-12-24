using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Server.Web;

namespace Server
{
    public enum CalibrationSessionKind { Camera, Stereo }

    // One interactive calibration run: a private native calibrator plus a WebRTC preview sink (and an MJPEG one made on demand
    // when WebRTC cannot connect), all kept out of SinkManager (and therefore out of the graph, data.json and graph profiles).
    public sealed class CalibrationSession
    {
        public int Id { get; init; }
        public CalibrationSessionKind Kind { get; init; }
        public int PreviewSinkId { get; init; }
        // the MJPEG sink the page asks for when the WebRTC preview cannot connect (see EnsureFallbackPreview); -1 until then
        public int FallbackPreviewSinkId { get; set; } = -1;
        public int SourceId { get; init; }
        public int? Source2Id { get; init; }
        // ROI sources the session created to split one camera into eyes; deleted with the session
        public int[] OwnedRoiSourceIds { get; init; } = Array.Empty<int>();
        public string? CameraPath { get; init; }
        // A camera session sees the frames as the camera's frame transform turns them, so what it calibrates is the turned picture; these
        // let the result be carried back to the camera's own pixels (what is stored) and detect the transform changing mid-session.
        public FrameTransformDto Transform { get; init; }
        public int NativeWidth { get; init; }
        public int NativeHeight { get; init; }
        public string? Camera2Path { get; init; }
        // camera sources the session switched on, with whether each was already running beforehand
        public IReadOnlyDictionary<int, bool> ManagedSources { get; init; } = new Dictionary<int, bool>();
        public DateTime LastUsedUtc { get; set; } = DateTime.UtcNow;
    }

    // Owns the lifetime of calibration sessions. A session id is the native calibrator's id, so it comes from
    // the same allocator as graph node ids and cannot collide with them.
    public class CalibrationSessionManager
    {
        public static CalibrationSessionManager Instance { get; } = new CalibrationSessionManager();

        private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(15);

        private readonly ConcurrentDictionary<int, CalibrationSession> sessions = new();
        private readonly Timer idleSweep;

        private CalibrationSessionManager()
        {
            idleSweep = new Timer(_ => StopIdle(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
            AppDomain.CurrentDomain.ProcessExit += (_, _) => StopAll();
        }

        public IReadOnlyCollection<CalibrationSession> GetAll() => sessions.Values.ToList();

        public CalibrationSession Get(int sessionId)
        {
            if (!sessions.TryGetValue(sessionId, out var session))
                throw ApiException.NotFound($"no calibration session with id {sessionId}");
            session.LastUsedUtc = DateTime.UtcNow;
            return session;
        }

        private CalibrationSession GetOfKind(int sessionId, CalibrationSessionKind kind)
        {
            var session = Get(sessionId);
            if (session.Kind != kind) throw ApiException.BadRequest($"session {sessionId} is a {session.Kind} session");
            return session;
        }

        // The key a single-camera calibration is saved under: the device path, or the path plus the half for a split (crop) source.
        private static string RequireCalibrationKey(int sourceId)
        {
            Source source = SourceManager.Instance.GetSourceById(sourceId)
                ?? throw ApiException.NotFound($"no source with id {sourceId}");
            return CalibrationManager.KeyFor(source)
                ?? throw ApiException.BadRequest($"source {sourceId} is not a camera or a half of one");
        }

        private static string RequireCameraPath(int sourceId)
        {
            Source source = SourceManager.Instance.GetSourceById(sourceId)
                ?? throw ApiException.NotFound($"no source with id {sourceId}");
            return source.CameraHardwareInfo?.path
                ?? throw ApiException.BadRequest($"source {sourceId} is not a camera");
        }

        // Binds the calibrator's overlay output to a fresh WebRTC sink (signalled through the webrtcSink routes by its id). A build without
        // WebRTC gets an MJPEG sink instead, which is also reported as the fallback, so the page shows MJPEG straight away.
        internal static int CreatePreview(int calibratorId, out int fallbackId)
        {
            fallbackId = -1;
            int previewId;
            try
            {
                previewId = ManagerWrapper.Instance.CreateWebRTCSink(4000, 30, ManagerWrapper.Instance.GetPreferredWebRTCEncoder());
            }
            catch (ApplicationException)
            {
                previewId = ManagerWrapper.Instance.CreateMjpegSink(80);
                fallbackId = previewId;
            }
            ManagerWrapper.Instance.BindSourceToSink(calibratorId, previewId);
            ManagerWrapper.Instance.StartSinkById(previewId);
            return previewId;
        }

        // The MJPEG preview for a page whose WebRTC preview failed to connect: made once, served by /stream/mjpeg, deleted with the session.
        public int EnsureFallbackPreview(int sessionId)
        {
            CalibrationSession session = Get(sessionId);
            lock (session)
            {
                if (session.FallbackPreviewSinkId < 0)
                {
                    int fallbackId = ManagerWrapper.Instance.CreateMjpegSink(80);
                    ManagerWrapper.Instance.BindSourceToSink(session.Id, fallbackId);
                    ManagerWrapper.Instance.StartSinkById(fallbackId);
                    session.FallbackPreviewSinkId = fallbackId;
                }
                return session.FallbackPreviewSinkId;
            }
        }

        // Stereo calibration pairs and splits frames by pixel, so those sessions still need untransformed frames. (A single-camera session does not:
        // it calibrates the turned picture and RunCamera carries the result back to the camera's own pixels.)
        private static void RequireNoTransform(int sourceId)
        {
            if (SourceManager.Instance.GetSourceById(sourceId)?.Transform is { IsIdentity: false })
                throw ApiException.BadRequest("clear this camera's frame transform before running a stereo calibration; stereo calibration works on the camera's own pixels");
        }

        // A checkerboard needs more than two inner corners each way (cv::findChessboardCorners throws for fewer, on every frame, and a cleared number
        // field in the UI sends 0), and the square size has to be a positive number of metres.
        private static void RequireBoard(CalibrationBoardType boardType, int rows, int cols, float squareSizeMeters)
        {
            if (boardType == CalibrationBoardType.BOARD_CHECKERBOARD && (rows < 3 || cols < 3))
                throw ApiException.BadRequest("a checkerboard needs at least 3 inner corners in each direction (rows and cols)");
            if (rows > 100 || cols > 100) throw ApiException.BadRequest("rows and cols must not be above 100");
            if (!(squareSizeMeters > 0.0f && squareSizeMeters < 10.0f)) throw ApiException.BadRequest("the square size must be a positive number of metres");
        }

        public CalibrationSession StartCamera(int sourceId, CalibrationBoardType boardType, int rows, int cols,
            float squareSizeMeters, float markerSizeMeters, int arucoDictionaryId)
        {
            RequireBoard(boardType, rows, cols, squareSizeMeters);
            string cameraPath = RequireCalibrationKey(sourceId);
            // a split half has no transform of its own (the camera it was cut from may); it is calibrated as the frames arrive
            bool isCrop = SourceManager.Instance.GetSourceById(sourceId)?.Type == SourceType.Crop;
            FrameTransformDto transform = isCrop ? default : SourceManager.Instance.GetCameraTransform(sourceId);
            var (nativeWidth, nativeHeight) = CalibrationManager.NativeSize(sourceId);
            bool wasActive = SourceManager.Instance.IsSourceActive(sourceId);

            int id = ManagerWrapper.Instance.CreateCameraCalibrator(boardType, rows, cols, squareSizeMeters, markerSizeMeters, arucoDictionaryId);
            int previewId = -1;
            int fallbackId = -1;
            try
            {
                ManagerWrapper.Instance.BindSourceToSink(sourceId, id);
                SourceManager.Instance.EnableSourceById(sourceId);
                ManagerWrapper.Instance.StartSinkById(id);
                previewId = CreatePreview(id, out fallbackId);
            }
            catch
            {
                if (previewId >= 0) ManagerWrapper.Instance.DeleteSink(previewId);
                ManagerWrapper.Instance.DeleteSink(id);
                throw;
            }

            var session = new CalibrationSession
            {
                Id = id, Kind = CalibrationSessionKind.Camera, PreviewSinkId = previewId, FallbackPreviewSinkId = fallbackId,
                SourceId = sourceId, CameraPath = cameraPath,
                Transform = transform, NativeWidth = nativeWidth, NativeHeight = nativeHeight,
                ManagedSources = new Dictionary<int, bool> { [sourceId] = wasActive },
            };
            sessions[id] = session;
            return session;
        }

        // Left and right are two real camera sources.
        public CalibrationSession StartStereo(int leftSourceId, int rightSourceId, CalibrationBoardType boardType,
            int rows, int cols, float squareSizeMeters)
        {
            RequireBoard(boardType, rows, cols, squareSizeMeters);
            string leftPath = RequireCameraPath(leftSourceId);
            string rightPath = RequireCameraPath(rightSourceId);
            RequireNoTransform(leftSourceId);
            RequireNoTransform(rightSourceId);
            return StartStereoCore(leftSourceId, rightSourceId, leftPath, rightPath, Array.Empty<int>(),
                new[] { leftSourceId, rightSourceId }, boardType, rows, cols, squareSizeMeters);
        }

        // One side-by-side stereo camera: its frame is split into left/right halves by two ROI sources owned by the session.
        public CalibrationSession StartStereoSplit(int cameraSourceId, CalibrationBoardType boardType,
            int rows, int cols, float squareSizeMeters)
        {
            RequireBoard(boardType, rows, cols, squareSizeMeters);
            string cameraPath = RequireCameraPath(cameraSourceId);
            RequireNoTransform(cameraSourceId);
            CameraMode mode = ManagerWrapper.Instance.GetCameraCurrentMode(cameraSourceId);
            int leftWidth = mode.width / 2;
            int rightWidth = mode.width - leftWidth;

            int leftId = ManagerWrapper.Instance.CreateRoiSource(cameraSourceId, 0, 0, leftWidth, mode.height);
            int rightId = ManagerWrapper.Instance.CreateRoiSource(cameraSourceId, leftWidth, 0, rightWidth, mode.height);
            try
            {
                return StartStereoCore(leftId, rightId, cameraPath, cameraPath, new[] { leftId, rightId },
                    new[] { cameraSourceId }, boardType, rows, cols, squareSizeMeters);
            }
            catch
            {
                ManagerWrapper.Instance.DeleteSource(leftId);
                ManagerWrapper.Instance.DeleteSource(rightId);
                throw;
            }
        }

        private CalibrationSession StartStereoCore(int leftId, int rightId, string? leftPath, string? rightPath,
            int[] ownedRoiIds, int[] managedSourceIds, CalibrationBoardType boardType, int rows, int cols, float squareSizeMeters)
        {
            var wasActive = managedSourceIds.ToDictionary(id => id, id => SourceManager.Instance.IsSourceActive(id));

            int id = ManagerWrapper.Instance.CreateStereoCalibrator(boardType, rows, cols, squareSizeMeters);
            int previewId = -1;
            int fallbackId = -1;
            try
            {
                if (!ManagerWrapper.Instance.BindStereoSources(id, leftId, rightId))
                    throw ApiException.BadRequest($"could not bind sources {leftId} and {rightId}");
                foreach (int sourceId in managedSourceIds) SourceManager.Instance.EnableSourceById(sourceId);
                foreach (int roiId in ownedRoiIds) ManagerWrapper.Instance.StartSinkById(roiId);
                ManagerWrapper.Instance.StartSinkById(id);
                previewId = CreatePreview(id, out fallbackId);
            }
            catch
            {
                if (previewId >= 0) ManagerWrapper.Instance.DeleteSink(previewId);
                ManagerWrapper.Instance.DeleteSink(id);
                throw;
            }

            var session = new CalibrationSession
            {
                Id = id, Kind = CalibrationSessionKind.Stereo, PreviewSinkId = previewId, FallbackPreviewSinkId = fallbackId,
                SourceId = leftId, Source2Id = rightId, OwnedRoiSourceIds = ownedRoiIds,
                CameraPath = leftPath, Camera2Path = rightPath,
                ManagedSources = wasActive,
            };
            sessions[id] = session;
            return session;
        }

        // Tears down the native nodes and disables any source this session switched on that no graph sink uses.
        public void Stop(int sessionId)
        {
            if (!sessions.TryRemove(sessionId, out var session)) return;

            ManagerWrapper.Instance.DeleteSink(session.PreviewSinkId);
            if (session.FallbackPreviewSinkId >= 0 && session.FallbackPreviewSinkId != session.PreviewSinkId) ManagerWrapper.Instance.DeleteSink(session.FallbackPreviewSinkId);
            ManagerWrapper.Instance.DeleteSink(session.Id);

            foreach (int roiId in session.OwnedRoiSourceIds) ManagerWrapper.Instance.DeleteSource(roiId);
            foreach (var (sourceId, wasActive) in session.ManagedSources) ReleaseSource(sourceId, wasActive);
        }

        private static void ReleaseSource(int sourceId, bool wasActive)
        {
            if (wasActive) return;
            bool usedByGraph = SinkManager.Instance.GetAllSinks()
                .Any(s => s.Source?.Id == sourceId || s.Source2?.Id == sourceId);
            if (!usedByGraph) SourceManager.Instance.DisableSourceById(sourceId);
        }

        private void StopIdle()
        {
            var cutoff = DateTime.UtcNow - IdleTimeout;
            foreach (var session in sessions.Values.Where(s => s.LastUsedUtc < cutoff).ToList())
            {
                try { Stop(session.Id); } catch (Exception) { /* best effort; the next sweep retries nothing, the session is gone */ }
            }
        }

        private void StopAll()
        {
            foreach (int id in sessions.Keys.ToList())
            {
                try { Stop(id); } catch (Exception) { /* process is exiting */ }
            }
        }

        // --- camera session operations ---

        public bool SaveCameraDetection(int sessionId) =>
            ManagerWrapper.Instance.SaveCameraCalibrationBoardDetection(GetOfKind(sessionId, CalibrationSessionKind.Camera).Id);

        public int GetCameraSnapshotCount(int sessionId) =>
            ManagerWrapper.Instance.GetCameraCalibrationSnapshotCount(GetOfKind(sessionId, CalibrationSessionKind.Camera).Id);

        public bool RemoveCameraSnapshot(int sessionId, int index) =>
            ManagerWrapper.Instance.RemoveCameraCalibrationSnapshot(GetOfKind(sessionId, CalibrationSessionKind.Camera).Id, index);

        public void ClearCameraSnapshots(int sessionId) =>
            ManagerWrapper.Instance.ClearCameraCalibrationSnapshots(GetOfKind(sessionId, CalibrationSessionKind.Camera).Id);

        // Runs cv::calibrateCamera over the saved snapshots and persists the result under the camera's device path.
        public CameraCalibrationResult RunCamera(int sessionId)
        {
            var session = GetOfKind(sessionId, CalibrationSessionKind.Camera);
            if (SourceManager.Instance.GetCameraTransform(session.SourceId) != session.Transform)
                throw ApiException.BadRequest("the camera's frame transform changed during this calibration, so the snapshots no longer match; stop and start the calibration again");
            var result = ManagerWrapper.Instance.RunCameraCalibration(session.Id);
            // the result describes the turned frames the session saw; the store keeps calibrations for the camera's own pixels
            var native = session.Transform.IsIdentity ? result
                : ManagerWrapper.Instance.InverseTransformCameraCalibration(result, session.Transform.ToNative(), session.NativeWidth, session.NativeHeight);
            CalibrationManager.Instance.SaveResult(session.CameraPath, native);
            return result;
        }

        public CameraCalibrationResult GetCameraResult(int sessionId) =>
            ManagerWrapper.Instance.GetCameraCalibrationResult(GetOfKind(sessionId, CalibrationSessionKind.Camera).Id);

        public CalibrationCoverageDto GetCameraCoverage(int sessionId)
        {
            int id = GetOfKind(sessionId, CalibrationSessionKind.Camera).Id;
            int count = ManagerWrapper.Instance.GetCameraCalibrationSnapshotCount(id);
            var snapshots = new double[count][];
            for (int i = 0; i < count; i++)
                snapshots[i] = ManagerWrapper.Instance.GetCameraCalibrationSnapshotCorners(id, i).ToArray();
            return new CalibrationCoverageDto(
                ManagerWrapper.Instance.GetCameraCalibrationFrameWidth(id),
                ManagerWrapper.Instance.GetCameraCalibrationFrameHeight(id),
                snapshots);
        }

        // --- stereo session operations ---

        public bool SaveStereoDetection(int sessionId) =>
            ManagerWrapper.Instance.SaveStereoCalibrationDetection(GetOfKind(sessionId, CalibrationSessionKind.Stereo).Id);

        public int GetStereoPairCount(int sessionId) =>
            ManagerWrapper.Instance.GetStereoCalibrationPairCount(GetOfKind(sessionId, CalibrationSessionKind.Stereo).Id);

        public bool RemoveStereoPair(int sessionId, int index) =>
            ManagerWrapper.Instance.RemoveStereoCalibrationPair(GetOfKind(sessionId, CalibrationSessionKind.Stereo).Id, index);

        public void ClearStereoPairs(int sessionId) =>
            ManagerWrapper.Instance.ClearStereoCalibrationPairs(GetOfKind(sessionId, CalibrationSessionKind.Stereo).Id);

        // Runs cv::stereoCalibrate + cv::stereoRectify over the saved pairs and persists the result under both device paths.
        public StereoCalibrationResult RunStereo(int sessionId)
        {
            var session = GetOfKind(sessionId, CalibrationSessionKind.Stereo);
            var result = ManagerWrapper.Instance.RunStereoCalibration(session.Id);
            StereoCalibrationManager.Instance.SaveResult(session.CameraPath, session.Camera2Path, result);
            return result;
        }

        public StereoCalibrationResult GetStereoResult(int sessionId) =>
            ManagerWrapper.Instance.GetStereoCalibrationResult(GetOfKind(sessionId, CalibrationSessionKind.Stereo).Id);

        public CalibrationCoverageDto GetStereoCoverage(int sessionId, string eye)
        {
            int id = GetOfKind(sessionId, CalibrationSessionKind.Stereo).Id;
            int count = ManagerWrapper.Instance.GetStereoCalibrationPairCount(id);
            var pairs = new double[count][];
            for (int i = 0; i < count; i++)
                pairs[i] = ManagerWrapper.Instance.GetStereoCalibrationPairCorners(id, i, eye).ToArray();
            return new CalibrationCoverageDto(
                ManagerWrapper.Instance.GetStereoCalibrationFrameWidth(id),
                ManagerWrapper.Instance.GetStereoCalibrationFrameHeight(id),
                pairs);
        }

        // The stereo calibrator's per-frame JSON status (foundLeft, foundRight, skew).
        public string GetStatusJson(int sessionId) =>
            ManagerWrapper.Instance.GetSinkResult(Get(sessionId).Id);
    }
}
