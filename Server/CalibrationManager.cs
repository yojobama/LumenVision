using System.Text.Json;

namespace Server
{
    public class StoredCalibration
    {
        public string CameraPath { get; set; } = "";
        public CameraCalibrationResult Result { get; set; } = new CameraCalibrationResult();
        public long CalibratedAtUnixMs { get; set; }
    }

    // Reports whether a camera has a calibration and whether it matches the camera's current resolution.
    public record struct CalibrationStatus(bool HasCalibration, bool MatchesCurrentResolution, int? CalibratedWidth, int? CalibratedHeight);

    // Persists calibration results keyed by camera device path + resolution (a result is only valid
    // at the resolution it was computed at), so they survive a server restart. One half of a split camera (a crop source) is calibrated
    // on its own, under the camera's path plus the half ("/dev/v4l/...#left"), because its two halves share a path and a resolution.
    public class CalibrationManager
    {
        public static CalibrationManager Instance { get; } = new CalibrationManager();

        private readonly string path = "calibrations.json";
        private readonly List<StoredCalibration> calibrations = new();

        private CalibrationManager()
        {
            Load();
        }

        private void Load()
        {
            if (!File.Exists(path)) return;
            try
            {
                var loaded = JsonSerializer.Deserialize<List<StoredCalibration>>(File.ReadAllText(path));
                if (loaded != null) calibrations.AddRange(loaded);
            }
            catch (Exception) { /* corrupt file - start empty rather than crash the server */ }
        }

        private void Save()
        {
            File.WriteAllText(path, JsonSerializer.Serialize(calibrations, new JsonSerializerOptions { WriteIndented = true }));
        }

        // The key a source's calibration is stored under: a camera's device path, or the device path plus the half for a split (crop) source;
        // null for anything with no device behind it (a video or image file).
        public static string? KeyFor(Source? source)
        {
            if (source == null) return null;
            if (source.CameraHardwareInfo?.path is string path) return path;
            if (source.Type == SourceType.Crop && source.CropParentId is int parentId
                && SourceManager.Instance.GetSourceById(parentId)?.CameraHardwareInfo?.path is string parentPath)
            {
                string part = source.CropLayout ?? (source.CropRegion is CropRegionDto r ? $"{r.X},{r.Y},{r.Width},{r.Height}" : "crop");
                return parentPath + "#" + part;
            }
            return null;
        }

        // The picture size a source's calibration is for: the camera's current mode, or the region a split source keeps.
        public static (int width, int height) NativeSize(int sourceId)
        {
            Source? source = SourceManager.Instance.GetSourceById(sourceId);
            if (source?.Type == SourceType.Crop && source.CropRegion is CropRegionDto r) return (r.Width, r.Height);
            CameraMode mode = ManagerWrapper.Instance.GetCameraCurrentMode(sourceId);
            return (mode.width, mode.height);
        }

        // persists the result under the camera's key (see KeyFor); not persisted without one (e.g. a video file)
        public void SaveResult(string? cameraPath, CameraCalibrationResult result)
        {
            if (cameraPath == null) return;

            calibrations.RemoveAll(c => c.CameraPath == cameraPath && c.Result.imageWidth == result.imageWidth && c.Result.imageHeight == result.imageHeight);
            calibrations.Add(new StoredCalibration
            {
                CameraPath = cameraPath,
                Result = result,
                CalibratedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            });
            Save();

            // detectors already bound to this camera pick the new calibration up now, not at their next restart
            foreach (int sourceId in SourceManager.Instance.GetAllSourceIds())
                if (KeyFor(SourceManager.Instance.GetSourceById(sourceId)) == cameraPath)
                    SinkManager.Instance.RefreshDetectorCalibrations(sourceId);
        }

        public StoredCalibration? GetLatest(string cameraPath, int width, int height)
        {
            return calibrations
                .Where(c => c.CameraPath == cameraPath && c.Result.imageWidth == width && c.Result.imageHeight == height)
                .OrderByDescending(c => c.CalibratedAtUnixMs)
                .FirstOrDefault();
        }

        // The saved calibration for a camera source at its current resolution; null for non-camera sources or when none matches.
        public CameraCalibrationResult? GetForSource(int sourceId)
        {
            Source? source = SourceManager.Instance.GetSourceById(sourceId);
            string? cameraPath = KeyFor(source);
            if (cameraPath == null) return null;
            var (width, height) = NativeSize(sourceId);
            CameraCalibrationResult? native = GetLatest(cameraPath, width, height)?.Result;
            if (source!.Type == SourceType.Crop) return native; // a split half is calibrated as it is; the frame transform belongs to the camera it was cut from
            // calibrations are stored for the camera's own pixels; a transformed source needs them carried across
            FrameTransformDto transform = SourceManager.Instance.GetCameraTransform(sourceId);
            return native != null && !transform.IsIdentity ? ManagerWrapper.Instance.TransformCameraCalibration(native, transform.ToNative()) : native;
        }

        public List<StoredCalibration> GetAll() => calibrations;

        // Ignores the current resolution when looking up, then compares against the camera's actual mode,
        // to tell "never calibrated" from "calibrated at a different resolution".
        public CalibrationStatus GetCalibrationStatus(int sourceId)
        {
            Source? source = SourceManager.Instance.GetSourceById(sourceId);
            string? cameraPath = KeyFor(source);
            if (cameraPath == null) return new CalibrationStatus(false, false, null, null);

            StoredCalibration? latest = calibrations
                .Where(c => c.CameraPath == cameraPath)
                .OrderByDescending(c => c.CalibratedAtUnixMs)
                .FirstOrDefault();
            if (latest == null) return new CalibrationStatus(false, false, null, null);

            var (currentWidth, currentHeight) = NativeSize(sourceId);
            bool matches = latest.Result.imageWidth == currentWidth && latest.Result.imageHeight == currentHeight;
            return new CalibrationStatus(true, matches, latest.Result.imageWidth, latest.Result.imageHeight);
        }
    }
}
