
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Server
{
    public class SinkManager
    {
        public static SinkManager Instance { get; } = new SinkManager();

        private List<Sink> sinks;

        private SinkManager()
        {
            sinks = new List<Sink>();
        }

        // Returns the native per-sink result JSON.
        public string GetResult(int sinkId) => ManagerWrapper.Instance.GetSinkResult(sinkId);
        public string GetAllResults() => ManagerWrapper.Instance.GetAllSinkResults();

        public Sink GetSinkById(int id)
        {
            foreach (var sink in sinks)
            {
                if (sink.Id == id)
                {
                    return sink;
                }
            }

            return null;
        }

        public int[] getAllSinkIds()
        {
            List<int> ids = new List<int>();
            foreach (var sink in sinks)
            {
                ids.Add(sink.Id);
            }

            return ids.ToArray();
        }

        public List<Sink> GetAllSinks()
        {
            return sinks;
        }

        public void SetSinkName(int sinkId, string dstName)
        {
            if (string.IsNullOrWhiteSpace(dstName)) throw Server.Web.ApiException.BadRequest("a name is required");
            Sink sink = sinks.FirstOrDefault(s => s.Id == sinkId) ?? throw Server.Web.ApiException.NotFound($"no sink with id {sinkId}");
            sink.Name = dstName.Trim();
            DB.Instance.Save();
        }

        // the stream sinks that only exist to preview a node: the viewer's WebRTC/MJPEG badges, which mean nothing once what they show is gone
        public void DeletePreviewsOf(int nodeId)
        {
            var previews = sinks.Where(s => (s.Type == SinkType.WebRTCSink || s.Type == SinkType.MjpegSink) && s.Source != null && s.Source.Id == nodeId)
                .Select(s => s.Id).ToList();
            foreach (int previewId in previews) DeleteSink(previewId);
        }

        // previews the viewer made ("<node>-preview") that are bound to nothing, left behind by a node deleted before previews were removed with their node
        public int DeleteOrphanPreviews()
        {
            var orphans = sinks.Where(s => (s.Type == SinkType.WebRTCSink || s.Type == SinkType.MjpegSink) && s.Source == null
                && s.Name != null && s.Name.EndsWith("-preview", StringComparison.Ordinal)).Select(s => s.Id).ToList();
            foreach (int id in orphans) DeleteSink(id);
            return orphans.Count;
        }

        public void DeleteSink(int sinkId)
        {
            DeletePreviewsOf(sinkId);
            // The nodes that read this one (a recording, the NetworkTables sink, a depth fusion node) lose their input: the native Manager unbinds
            // them, and their records must not keep pointing at an id that no longer exists - it is saved, and the next start's restore fails on it.
            foreach (Sink reader in sinks.Where(s => s.Id != sinkId && (s.Source?.Id == sinkId || s.Source2?.Id == sinkId || s.DepthSourceId == sinkId)).ToList())
            {
                if (reader.Source?.Id == sinkId) reader.Source = null;
                if (reader.Source2?.Id == sinkId) reader.Source2 = null;
                if (reader.DepthSourceId == sinkId)
                {
                    try { ManagerWrapper.Instance.ClearDepthFusionDepthNode(reader.Id); } catch (Exception) { /* the node may be gone already */ }
                    reader.DepthSourceId = null;
                }
            }
            // the control service remembers which node names it has already given this NetworkTablesSink; a sink made again under the same id (a graph
            // profile restores its nodes with their old ids) is a new native object that has been given none of them
            if (GetSinkById(sinkId)?.Type == SinkType.NetworkTablesSink) NetworkTablesControlService.ForgetSink(sinkId);
            ManagerWrapper.Instance.DeleteSink(sinkId);
            sinks.RemoveAll(sink => sink.Id == sinkId);
            appliedObjectDetectionCalibrations.Remove(sinkId);
            DB.Instance.Save();
        }

        public int AddSink(string name, string type, int? id = null)
        {
            // Normalise the type name so matching is case-insensitive
            type = (type ?? string.Empty).Trim().ToLowerInvariant();

            if (id.HasValue)
            {
                switch (type)
                {
                    // "apriltagsink" is what DB.Load() passes (lower-cased SinkType.ApriltagSink);
                    // "apriltag" and "apritlag" are accepted short forms.
                    case "apriltagsink":
                    case "apriltag":
                    case "apritlag": 
                        id = ManagerWrapper.Instance.CreateApriltagDetector(id.Value);
                        sinks.Add(new Sink(id.Value, name, SinkType.ApriltagSink));
                        break;
                    case "objectdetectionsink":
                    case "ObjectDetectionSink":
                        // Unreachable in practice: the no-model CreateObjectDetectionSink overload always throws.
                        id = ManagerWrapper.Instance.CreateObjectDetectionSink(ObjectDetectionProvider.ONNX, id.Value);
                        sinks.Add(new Sink(id.Value, name, SinkType.ObjectDetectionSink));
                        break;
                    case "depthfusionsink":
                        id = ManagerWrapper.Instance.CreateDepthFusionNode(id.Value);
                        sinks.Add(new Sink(id.Value, name, SinkType.DepthFusionSink));
                        break;
                    // StereoDepthSink is not restorable here: it needs a backend, calibration result and depth range
                    // this signature cannot carry, so DB.Load() re-creates it as a no-op (id stays unset).
                }
                return id.GetValueOrDefault(-1);
            }
            else
            {
                switch (type)
                {
                    case "apriltagsink":
                    case "apriltag":
                    case "apritlag":
                        id = ManagerWrapper.Instance.CreateApriltagDetector();
                        sinks.Add(new Sink(id.Value, name, SinkType.ApriltagSink));
                        break;
                    case "objectdetectionsink":
                        id = ManagerWrapper.Instance.CreateObjectDetectionSink(ObjectDetectionProvider.ONNX);
                        sinks.Add(new Sink(id.Value, name, SinkType.ObjectDetectionSink));
                        break;
                    case "depthfusionsink":
                        id = ManagerWrapper.Instance.CreateDepthFusionNode();
                        sinks.Add(new Sink(id.Value, name, SinkType.DepthFusionSink));
                        break;
                }

                DB.Instance.Save();
                return id.GetValueOrDefault(-1);
            }
        }

        // creates an ApriltagSink using the saved calibration of a camera source at its current resolution,
        // so the apriltag detections can be translated into real world tag locations
        public int AddApriltagSinkForCamera(string name, int sourceId, double tagSize)
        {
            RequireTagSize(tagSize);
            CameraCalibrationResult calibration = CalibrationManager.Instance.GetForSource(sourceId)
                ?? throw Server.Web.ApiException.BadRequest($"no saved calibration for source {sourceId} at its current resolution");
            int id = ManagerWrapper.Instance.CreateApriltagDetector(calibration, tagSize);
            sinks.Add(NewApriltagSinkRecord(id, name, tagSize, ApriltagBackendKind.APRILTAG_BACKEND_CPU, 0, 0.0f, true));
            DB.Instance.Save();
            return id;
        }

        // Gives an AprilTag sink explicit camera intrinsics, for a source with no calibration of its own (a video or image file, such as a rendered
        // test video). A camera source's detectors are refreshed from its saved calibration (RefreshDetectorCalibrations), which replaces this.
        public void SetApriltagCalibration(int sinkId, CameraCalibrationResult calibration)
        {
            Sink sink = GetSinkById(sinkId) ?? throw Server.Web.ApiException.NotFound($"no sink with id {sinkId}");
            if (sink.Type != SinkType.ApriltagSink) throw Server.Web.ApiException.BadRequest($"sink {sinkId} is not an AprilTag sink");
            if (!(calibration.fx > 0 && calibration.fy > 0) || calibration.imageWidth <= 0 || calibration.imageHeight <= 0)
                throw Server.Web.ApiException.BadRequest("the focal lengths and the image size must be positive");
            ManagerWrapper.Instance.SetApriltagDetectorCalibration(sinkId, calibration);
        }

        // creates an ApriltagSink with an explicit backend (CPU or Vulkan) and no calibration data.
        // frameWidth/frameHeight are a hint (0 is fine); nthreads/quadDecimate <= 0 mean the backend default (see ApriltagTuning).
        public int AddApriltagSinkWithBackend(string name, double tagSize, ApriltagBackendKind backend, int frameWidth, int frameHeight,
            int nthreads = 0, float quadDecimate = 0.0f, bool refineEdges = true, RefineEdgesMode refineMode = RefineEdgesMode.REFINE_EXACT,
            ApriltagAdvancedTuning? advanced = null)
        {
            RequireTagSize(tagSize);
            int id = ManagerWrapper.Instance.CreateApriltagDetector(new CameraCalibrationResult(), tagSize, backend, frameWidth, frameHeight,
                MakeTuning(nthreads, quadDecimate, refineEdges, refineMode, advanced));
            sinks.Add(NewApriltagSinkRecord(id, name, tagSize, backend, nthreads, quadDecimate, refineEdges, refineMode, advanced));
            DB.Instance.Save();
            return id;
        }

        // ASP.NET binds "NaN", "Infinity" and "1e40" to a float or double. System.Text.Json refuses to write a non-finite number, so one such value
        // stored on a record makes every later save of data.json (and every state broadcast, which serialises each sink) throw until a restart.
        // The range checks below are written so that NaN fails them (a comparison with NaN is false).
        internal static void RequireFinite(string what, double value)
        {
            if (!double.IsFinite(value)) throw Server.Web.ApiException.BadRequest($"{what} must be a finite number");
        }

        private static void RequireTagSize(double tagSize)
        {
            if (!(tagSize > 0.0 && tagSize < 10.0)) throw Server.Web.ApiException.BadRequest("tagSize must be a positive number of metres (under 10)");
        }

        private static ApriltagTuning MakeTuning(int nthreads, float quadDecimate, bool refineEdges, RefineEdgesMode refineMode,
            ApriltagAdvancedTuning? advanced = null)
        {
            if (!(quadDecimate >= 0.0f && quadDecimate < 1000.0f)) throw Server.Web.ApiException.BadRequest("quadDecimate must be a number from 0 up");
            if (advanced?.QuadSigma is float sigma) RequireFinite("quadSigma", sigma);
            if (advanced?.DecisionMargin is float margin) RequireFinite("decisionMargin", margin);
            if (advanced?.ProbeMargin is float probe) RequireFinite("probeMargin", probe);
            if (advanced?.PipelineDepth is < 1 or > 2) throw Server.Web.ApiException.BadRequest("pipelineDepth must be 1 or 2");
            if (advanced?.Levels is string levels)
            {
                if (!ApriltagAdvancedTuning.IsValidLevels(levels))
                    throw Server.Web.ApiException.BadRequest("levels must be up to 4 'D[b][:min-max]' entries separated by ';', with D from 1 to 8");
                if (levels.Length > 0 && advanced.Mode is ApriltagModeKind mode && mode != ApriltagModeKind.APRILTAG_MODE_SYNC)
                    throw Server.Web.ApiException.BadRequest("multi-level detection works only in synchronous mode");
            }
            var tuning = new ApriltagTuning { nthreads = nthreads, quadDecimate = quadDecimate, refineEdges = refineEdges, refineMode = refineMode };
            advanced?.ApplyTo(tuning);
            return tuning;
        }

        // the persisted record for an ApriltagSink, carrying the requested configuration for RestoreApriltagSink
        private static Sink NewApriltagSinkRecord(int id, string name, double tagSize, ApriltagBackendKind backend,
            int nthreads, float quadDecimate, bool refineEdges, RefineEdgesMode refineMode = RefineEdgesMode.REFINE_EXACT,
            ApriltagAdvancedTuning? advanced = null) =>
            new Sink(id, name, SinkType.ApriltagSink)
            {
                ApriltagAdvanced = advanced == null || advanced.IsDefault ? null : advanced.Clone(),
                ApriltagTagSize = tagSize,
                ApriltagBackend = backend,
                ApriltagThreads = nthreads,
                ApriltagQuadDecimate = quadDecimate,
                ApriltagRefineEdges = refineEdges,
                ApriltagRefineMode = refineMode,
            };

        // DB.Load() restore path: recreates the ApriltagSink at the same id with its saved tag size, backend and tuning
        public int RestoreApriltagSink(Sink persisted)
        {
            double tagSize = persisted.ApriltagTagSize ?? 0.1651;
            ApriltagBackendKind backend = persisted.ApriltagBackend ?? ApriltagBackendKind.APRILTAG_BACKEND_CPU;
            int nthreads = persisted.ApriltagThreads ?? 0;
            float quadDecimate = persisted.ApriltagQuadDecimate ?? 0.0f;
            bool refineEdges = persisted.ApriltagRefineEdges ?? true;
            RefineEdgesMode refineMode = persisted.ApriltagRefineMode ?? RefineEdgesMode.REFINE_EXACT;
            int id = ManagerWrapper.Instance.CreateApriltagDetector(persisted.Id, new CameraCalibrationResult(), tagSize,
                backend, 0, 0, MakeTuning(nthreads, quadDecimate, refineEdges, refineMode, persisted.ApriltagAdvanced));
            sinks.Add(NewApriltagSinkRecord(id, persisted.Name, tagSize, backend, nthreads, quadDecimate, refineEdges, refineMode, persisted.ApriltagAdvanced));
            ReloadFieldLayout(id);
            return id;
        }

        // reports the backend an ApriltagSink actually runs; may differ from the request if no usable Vulkan device was found
        public string GetApriltagBackendName(int sinkId)
        {
            return ManagerWrapper.Instance.GetApriltagDetectorBackendName(sinkId);
        }

        // Switches an existing ApriltagSink between CPU/Vulkan by rebuilding it at the same id and re-establishing its bindings.
        // nthreads/quadDecimate/refineEdges/refineMode default to the sink's current values; frame size is 0x0 so a Vulkan detector sizes itself from its first frame.
        public void SetApriltagBackend(int sinkId, ApriltagBackendKind backend, int? nthreads = null, float? quadDecimate = null,
            bool? refineEdges = null, RefineEdgesMode? refineMode = null, ApriltagAdvancedTuning? advanced = null)
        {
            Sink sink = GetSinkById(sinkId) ?? throw new ArgumentException($"no sink with id {sinkId}");
            if (sink.Type != SinkType.ApriltagSink)
                throw new ArgumentException($"sink {sinkId} is not an ApriltagSink");

            double tagSize = ManagerWrapper.Instance.GetApriltagDetectorTagSize(sinkId);
            CameraCalibrationResult calibration = ManagerWrapper.Instance.GetApriltagDetectorCalibration(sinkId);
            bool wasRunning = IsSinkRunning(sinkId);
            int? upstreamSourceId = sink.Source?.Id;
            List<int> downstreamSinkIds = GetSinksBoundToSource(sinkId);
            string name = sink.Name;
            // prefer the persisted request over the live read-back (which reports resolved or CPU-fallback values)
            int effectiveThreads = nthreads ?? sink.ApriltagThreads ?? ManagerWrapper.Instance.GetApriltagDetectorThreads(sinkId);
            float effectiveQuadDecimate = quadDecimate ?? sink.ApriltagQuadDecimate ?? ManagerWrapper.Instance.GetApriltagDetectorQuadDecimate(sinkId);
            bool effectiveRefineEdges = refineEdges ?? sink.ApriltagRefineEdges ?? ManagerWrapper.Instance.GetApriltagDetectorRefineEdges(sinkId);
            RefineEdgesMode effectiveRefineMode = refineMode ?? sink.ApriltagRefineMode ?? ManagerWrapper.Instance.GetApriltagDetectorRefineMode(sinkId);

            // settings given now replace the saved ones member by member; the rest are carried over
            ApriltagAdvancedTuning? effectiveAdvanced = advanced != null ? advanced.MergedOver(sink.ApriltagAdvanced) : sink.ApriltagAdvanced;

            DeleteSink(sinkId);

            ManagerWrapper.Instance.CreateApriltagDetector(sinkId, calibration, tagSize, backend, 0, 0,
                MakeTuning(effectiveThreads, effectiveQuadDecimate, effectiveRefineEdges, effectiveRefineMode, effectiveAdvanced));
            sinks.Add(NewApriltagSinkRecord(sinkId, name, tagSize, backend, effectiveThreads, effectiveQuadDecimate, effectiveRefineEdges, effectiveRefineMode, effectiveAdvanced));
            ReloadFieldLayout(sinkId);

            if (upstreamSourceId.HasValue) BindSourceToSink(sinkId, upstreamSourceId.Value);
            foreach (int downstreamId in downstreamSinkIds) BindSourceToSink(downstreamId, sinkId);
            if (wasRunning) EnableSinkById(sinkId);

            DB.Instance.Save();
        }

        // creates a WebRTCSink; bind it to a frame-producing node to stream that stage.
        // encoderName defaults to GetPreferredWebRTCEncoder().
        public int AddWebRTCSink(string name, int bitrateKbps = 4000, int fps = 30, string? encoderName = null)
        {
            int id = ManagerWrapper.Instance.CreateWebRTCSink(bitrateKbps, fps, encoderName ?? ManagerWrapper.Instance.GetPreferredWebRTCEncoder());
            sinks.Add(new Sink(id, name, SinkType.WebRTCSink));
            DB.Instance.Save();
            return id;
        }

        // creates an MjpegSink (fallback preview stream); jpegQuality uses cv::IMWRITE_JPEG_QUALITY's 0-100 scale
        public int AddMjpegSink(string name, int jpegQuality = 80)
        {
            int id = ManagerWrapper.Instance.CreateMjpegSink(jpegQuality);
            sinks.Add(new Sink(id, name, SinkType.MjpegSink));
            DB.Instance.Save();
            return id;
        }

        // Retunes a live MjpegSink and remembers the values. quality 1-100; scaleDivisor N streams 1/N of the width and height.
        public void SetMjpegSettings(int sinkId, int jpegQuality, int scaleDivisor)
        {
            Sink sink = RequireSink(sinkId, SinkType.MjpegSink);
            if (jpegQuality < 1 || jpegQuality > 100) throw Server.Web.ApiException.BadRequest("jpegQuality must be 1 to 100");
            if (scaleDivisor < 1 || scaleDivisor > 16) throw Server.Web.ApiException.BadRequest("scaleDivisor must be 1 to 16");
            ManagerWrapper.Instance.SetMjpegSinkSettings(sinkId, jpegQuality, scaleDivisor);
            sink.StreamJpegQuality = jpegQuality;
            sink.StreamScaleDivisor = scaleDivisor;
            DB.Instance.Save();
        }

        // Retunes a live WebRTCSink (its encoder restarts on the next frame) and remembers the values.
        public void SetWebRTCSettings(int sinkId, int bitrateKbps, int fps, int scaleDivisor)
        {
            Sink sink = RequireSink(sinkId, SinkType.WebRTCSink);
            if (bitrateKbps < 100 || bitrateKbps > 50000) throw Server.Web.ApiException.BadRequest("bitrateKbps must be 100 to 50000");
            if (fps < 1 || fps > 120) throw Server.Web.ApiException.BadRequest("fps must be 1 to 120");
            if (scaleDivisor < 1 || scaleDivisor > 16) throw Server.Web.ApiException.BadRequest("scaleDivisor must be 1 to 16");
            ManagerWrapper.Instance.SetWebRTCSinkSettings(sinkId, bitrateKbps, fps, scaleDivisor);
            sink.StreamBitrateKbps = bitrateKbps;
            sink.StreamFps = fps;
            sink.StreamScaleDivisor = scaleDivisor;
            DB.Instance.Save();
        }

        private Sink RequireSink(int sinkId, SinkType type)
        {
            Sink sink = GetSinkById(sinkId) ?? throw Server.Web.ApiException.NotFound($"no sink with id {sinkId}");
            if (sink.Type != type) throw Server.Web.ApiException.BadRequest($"sink {sinkId} is not a {type}");
            return sink;
        }

        // DB.Load() restore paths for the stream sinks: same id, saved tuning
        public int RestoreMjpegSink(Sink persisted)
        {
            int id = ManagerWrapper.Instance.CreateMjpegSink(persisted.Id, persisted.StreamJpegQuality ?? 80);
            sinks.Add(new Sink(id, persisted.Name, SinkType.MjpegSink)
            {
                StreamJpegQuality = persisted.StreamJpegQuality,
                StreamScaleDivisor = persisted.StreamScaleDivisor,
            });
            if (persisted.StreamScaleDivisor is int divisor && divisor > 1)
                ManagerWrapper.Instance.SetMjpegSinkSettings(id, persisted.StreamJpegQuality ?? 80, divisor);
            return id;
        }

        public int RestoreWebRTCSink(Sink persisted)
        {
            int bitrate = persisted.StreamBitrateKbps ?? 4000;
            int fps = persisted.StreamFps ?? 30;
            int id = ManagerWrapper.Instance.CreateWebRTCSink(persisted.Id, bitrate, fps, ManagerWrapper.Instance.GetPreferredWebRTCEncoder());
            sinks.Add(new Sink(id, persisted.Name, SinkType.WebRTCSink)
            {
                StreamBitrateKbps = persisted.StreamBitrateKbps,
                StreamFps = persisted.StreamFps,
                StreamScaleDivisor = persisted.StreamScaleDivisor,
            });
            if (persisted.StreamScaleDivisor is int divisor && divisor > 1)
                ManagerWrapper.Instance.SetWebRTCSinkSettings(id, bitrate, fps, divisor);
            return id;
        }

        public string GetMjpegFrameBase64(int sinkId) => ManagerWrapper.Instance.GetMjpegFrameBase64(sinkId);

        // The latest JPEG of an MjpegSink copied into `buffer`, which comes from (and is grown through) the shared array pool; returns the JPEG's
        // length, 0 when there is none yet. No per-frame allocation: a base64 string per frame made every frame a large-object allocation.
        public int CopyMjpegFrame(int sinkId, ref byte[] buffer)
        {
            while (true)
            {
                int length;
                var pin = System.Runtime.InteropServices.GCHandle.Alloc(buffer, System.Runtime.InteropServices.GCHandleType.Pinned);
                try
                {
                    length = ManagerWrapper.Instance.CopyMjpegFrame(sinkId, pin.AddrOfPinnedObject(), buffer.Length);
                }
                finally
                {
                    pin.Free();
                }
                if (length <= buffer.Length) return length;
                System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
                buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(length);
            }
        }

        // increments with every new JPEG of the sink, so a stream sends a frame only once
        public long GetMjpegFrameSequence(int sinkId) => ManagerWrapper.Instance.GetMjpegFrameSequence(sinkId);

        // creates a RecordSink; bind it to a frame-producing node to record segmented MP4 files plus a JSON-Lines telemetry sidecar.
        // dstFolder is relative to the working directory; defaults to a name-derived folder under "recordings/".
        public int AddRecordSink(string name, string? dstFolder = null, string? encoderName = null,
            int bitrateKbps = 4000, int fps = 30, int segmentSeconds = 300,
            long maxFolderSizeBytes = 0, int maxFileCount = 0)
        {
            string resolvedFolder = dstFolder ?? System.IO.Path.Combine("recordings", SanitizeFolderName(name));
            // GetPreferredWebRTCEncoder() returns the best H264 encoder this ffmpeg build has (h264_rkmpp or libx264); it is not WebRTC-specific.
            string resolvedEncoder = encoderName ?? ManagerWrapper.Instance.GetPreferredWebRTCEncoder();
            int id = ManagerWrapper.Instance.CreateRecordSink(resolvedFolder, resolvedEncoder, bitrateKbps, fps, segmentSeconds, maxFolderSizeBytes, maxFileCount);
            sinks.Add(new Sink(id, name, SinkType.RecordSink)
            {
                RecordDstFolder = resolvedFolder,
                RecordEncoderName = resolvedEncoder,
                RecordBitrateKbps = bitrateKbps,
                RecordSegmentSeconds = segmentSeconds,
                RecordMaxFolderSizeBytes = maxFolderSizeBytes,
                RecordMaxFileCount = maxFileCount,
            });
            DB.Instance.Save();
            return id;
        }

        // dstFolder is a filesystem path, so strip everything except alphanumerics, dash and underscore from the free-text name.
        private static string SanitizeFolderName(string name)
        {
            var sanitized = new System.Text.StringBuilder();
            foreach (char c in name)
            {
                sanitized.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            }
            return sanitized.Length > 0 ? sanitized.ToString() : "sink";
        }

        // DB.Load() restore path: RecordSink's config (dstFolder/encoder/segment/retention) does not fit AddSink's signature
        private readonly object _recordAllLock = new();

        // Starts a RecordSink bound directly to every source (reusing an existing one, else creating "<source name>-match"), or stops all running RecordSinks.
        // Idempotent and serialised so the NT poller and REST calls cannot create duplicates. Returns the number of running RecordSinks.
        public int SetAllRecording(bool enabled)
        {
            lock (_recordAllLock)
            {
                if (!enabled)
                {
                    foreach (var sink in sinks.Where(s => s.Type == SinkType.RecordSink).ToList())
                    {
                        if (IsSinkRunning(sink.Id)) SetSinkEnabled(sink.Id, false);
                    }
                    DB.Instance.Save();
                    return 0;
                }

                int running = 0;
                foreach (int sourceId in SourceManager.Instance.GetAllSourceIds())
                {
                    Source source = SourceManager.Instance.GetSourceById(sourceId);
                    if (source == null) continue;
                    int recordSinkId = FindOrCreateRecordSink(sourceId, $"{source.Name}-match");
                    if (!IsSinkRunning(recordSinkId)) SetSinkEnabled(recordSinkId, true);
                    running++;
                }
                DB.Instance.Save();
                return running;
            }
        }

        // the RecordSink bound to a node, created (and bound) when it has none
        private int FindOrCreateRecordSink(int nodeId, string name)
        {
            Sink? existing = sinks.FirstOrDefault(s => s.Type == SinkType.RecordSink && s.Source?.Id == nodeId);
            if (existing != null) return existing.Id;
            int recordSinkId = AddRecordSink(name);
            BindSourceToSink(recordSinkId, nodeId);
            return recordSinkId;
        }

        private string? NodeName(int nodeId) =>
            SourceManager.Instance.GetSourceById(nodeId)?.Name ?? sinks.FirstOrDefault(s => s.Id == nodeId)?.Name;

        // Starts or stops recording one node (a camera, a crop or a detector): a RecordSink bound to it records its frames. Idempotent.
        public void SetNodeRecording(int nodeId, bool enabled)
        {
            lock (_recordAllLock)
            {
                string name = NodeName(nodeId) ?? throw Server.Web.ApiException.NotFound($"no node with id {nodeId}");
                if (enabled)
                {
                    int recordSinkId = FindOrCreateRecordSink(nodeId, $"{name}-rec");
                    if (!IsSinkRunning(recordSinkId)) SetSinkEnabled(recordSinkId, true);
                    return;
                }
                foreach (Sink recordSink in sinks.Where(s => s.Type == SinkType.RecordSink && s.Source?.Id == nodeId).ToList())
                {
                    if (IsSinkRunning(recordSink.Id)) SetSinkEnabled(recordSink.Id, false);
                }
            }
        }

        public bool IsNodeRecording(int nodeId) =>
            sinks.Any(s => s.Type == SinkType.RecordSink && s.Source?.Id == nodeId && IsSinkRunning(s.Id));

        public bool IsAnyRecording() =>
            sinks.Any(s => s.Type == SinkType.RecordSink && IsSinkRunning(s.Id));

        public int RestoreRecordSink(Sink persisted)
        {
            string dstFolder = persisted.RecordDstFolder ?? System.IO.Path.Combine("recordings", persisted.Id.ToString());
            int id = ManagerWrapper.Instance.CreateRecordSink(persisted.Id, dstFolder,
                persisted.RecordEncoderName ?? ManagerWrapper.Instance.GetPreferredWebRTCEncoder(), persisted.RecordBitrateKbps ?? 4000, 30,
                persisted.RecordSegmentSeconds ?? 300, persisted.RecordMaxFolderSizeBytes ?? 0,
                persisted.RecordMaxFileCount ?? 0);
            sinks.Add(new Sink(id, persisted.Name, SinkType.RecordSink)
            {
                RecordDstFolder = dstFolder,
                RecordEncoderName = persisted.RecordEncoderName,
                RecordBitrateKbps = persisted.RecordBitrateKbps,
                RecordSegmentSeconds = persisted.RecordSegmentSeconds,
                RecordMaxFolderSizeBytes = persisted.RecordMaxFolderSizeBytes,
                RecordMaxFileCount = persisted.RecordMaxFileCount,
            });
            return id;
        }

        // filenames only, newest first; resolved against this sink's RecordDstFolder, never a caller-supplied path
        public List<string> GetRecordSinkSegments(int sinkId) =>
            ManagerWrapper.Instance.GetRecordSinkSegments(sinkId).ToList();
        public bool DeleteRecordSinkSegment(int sinkId, string filename) =>
            ManagerWrapper.Instance.DeleteRecordSinkSegment(sinkId, filename);

        // peerId names one viewer: each viewer has its own connection to the sink, so several can watch it at once (empty = one shared viewer)
        public string WebRTCCreateOffer(int sinkId, string peerId = "") => ManagerWrapper.Instance.WebRTCCreateOffer(sinkId, peerId);
        public void WebRTCSetAnswer(int sinkId, string sdp, string peerId = "") => ManagerWrapper.Instance.WebRTCSetAnswer(sinkId, sdp, peerId);
        public void WebRTCAddIceCandidate(int sinkId, string candidate, string mid, string peerId = "") =>
            ManagerWrapper.Instance.WebRTCAddIceCandidate(sinkId, candidate, mid, peerId);
        public bool IsWebRTCSinkConnected(int sinkId) => ManagerWrapper.Instance.IsWebRTCSinkConnected(sinkId);
        public string GetWebRTCSinkStatus(int sinkId) => ManagerWrapper.Instance.GetWebRTCSinkStatus(sinkId);

        // creates an ObjectDetectionSink running an uploaded model; the provider is fixed by ModelManager.AddModel from the file extension
        public int AddObjectDetectionSink(string name, int modelId, float? confThreshold = null, float? nmsThreshold = null)
        {
            var model = ModelManager.Instance.GetModel(modelId);
            if (model == null) throw new ArgumentException($"no model with id {modelId}");

            int id = ManagerWrapper.Instance.CreateObjectDetectionSink(
                model.Provider, model.ModelPath, model.LabelsPath, model.Variant,
                confThreshold ?? model.ConfThreshold, nmsThreshold ?? model.NmsThreshold, model.InputSize);
            appliedObjectDetectionCalibrations.Remove(id); // a new native detector starts uncalibrated
            sinks.Add(new Sink(id, name, SinkType.ObjectDetectionSink)
            {
                ObjectDetectionModelId = modelId,
                ObjectDetectionConfThreshold = confThreshold,
                ObjectDetectionNmsThreshold = nmsThreshold,
            });
            DB.Instance.Save();
            return id;
        }

        // DB.Load() restore path: recreates the ObjectDetectionSink at the same id from its saved model; false when the record carries no
        // model (older data) or the model no longer exists, in which case the sink is dropped
        public bool RestoreObjectDetectionSink(Sink persisted)
        {
            if (!persisted.ObjectDetectionModelId.HasValue) return false;
            var model = ModelManager.Instance.GetModel(persisted.ObjectDetectionModelId.Value);
            if (model == null) return false;

            int id = ManagerWrapper.Instance.CreateObjectDetectionSink(persisted.Id, model.Provider, model.ModelPath, model.LabelsPath,
                model.Variant, persisted.ObjectDetectionConfThreshold ?? model.ConfThreshold, persisted.ObjectDetectionNmsThreshold ?? model.NmsThreshold,
                model.InputSize);
            appliedObjectDetectionCalibrations.Remove(id); // a new native detector starts uncalibrated
            sinks.Add(new Sink(id, persisted.Name, SinkType.ObjectDetectionSink)
            {
                ObjectDetectionModelId = model.Id,
                ObjectDetectionConfThreshold = persisted.ObjectDetectionConfThreshold,
                ObjectDetectionNmsThreshold = persisted.ObjectDetectionNmsThreshold,
                ObjectTracking = persisted.ObjectTracking,
            });
            if (persisted.ObjectTracking is ObjectTrackingDto tracking) ManagerWrapper.Instance.SetObjectDetectionTracking(id, ToNative(tracking));
            return true;
        }

        // Retunes a running ObjectDetectionSink's model cutoffs (0.01-1) and remembers them on the sink, overriding its model's defaults.
        public void SetObjectDetectionThresholds(int sinkId, float confThreshold, float nmsThreshold)
        {
            Sink sink = RequireSink(sinkId, SinkType.ObjectDetectionSink);
            if (!(confThreshold >= 0.01f && confThreshold <= 1.0f)) throw Server.Web.ApiException.BadRequest("confThreshold must be 0.01 to 1");
            if (!(nmsThreshold >= 0.01f && nmsThreshold <= 1.0f)) throw Server.Web.ApiException.BadRequest("nmsThreshold must be 0.01 to 1");
            ManagerWrapper.Instance.SetObjectDetectionThresholds(sinkId, confThreshold, nmsThreshold);
            sink.ObjectDetectionConfThreshold = confThreshold;
            sink.ObjectDetectionNmsThreshold = nmsThreshold;
            DB.Instance.Save();
        }

        private static ObjectTrackingConfig ToNative(ObjectTrackingDto dto) => new ObjectTrackingConfig
        {
            enabled = dto.Enabled, minIoU = dto.MinIoU, minHits = dto.MinHits, maxAgeMs = dto.MaxAgeMs, classAware = dto.ClassAware,
        };

        // Turns an ObjectDetectionSink's tracking on or off and sets it (see ObjectTrackingDto); remembered on the sink and restored with it.
        public void SetObjectDetectionTracking(int sinkId, ObjectTrackingDto tracking)
        {
            Sink sink = RequireSink(sinkId, SinkType.ObjectDetectionSink);
            if (!(tracking.MinIoU >= 0.01 && tracking.MinIoU <= 0.99)) throw Server.Web.ApiException.BadRequest("minIoU must be 0.01 to 0.99");
            if (tracking.MinHits < 1 || tracking.MinHits > 30) throw Server.Web.ApiException.BadRequest("minHits must be 1 to 30");
            if (tracking.MaxAgeMs < 50 || tracking.MaxAgeMs > 10000) throw Server.Web.ApiException.BadRequest("maxAgeMs must be 50 to 10000");
            ManagerWrapper.Instance.SetObjectDetectionTracking(sinkId, ToNative(tracking));
            sink.ObjectTracking = tracking;
            DB.Instance.Save();
        }

        public ObjectTrackingDto GetObjectDetectionTracking(int sinkId)
        {
            RequireSink(sinkId, SinkType.ObjectDetectionSink);
            ObjectTrackingConfig native = ManagerWrapper.Instance.GetObjectDetectionTracking(sinkId);
            return new ObjectTrackingDto(native.enabled, native.minIoU, native.minHits, native.maxAgeMs, native.classAware);
        }

        // After a model's default cutoffs changed: the detectors running on it follow, unless their own cutoffs were set on the sink.
        public void ApplyModelThresholds(Model model)
        {
            foreach (Sink sink in sinks.Where(s => s.Type == SinkType.ObjectDetectionSink && s.ObjectDetectionModelId == model.Id).ToList())
            {
                ManagerWrapper.Instance.SetObjectDetectionThresholds(sink.Id,
                    sink.ObjectDetectionConfThreshold ?? model.ConfThreshold, sink.ObjectDetectionNmsThreshold ?? model.NmsThreshold);
            }
        }

        public (float Conf, float Nms, int? ModelId) GetObjectDetectionThresholds(int sinkId)
        {
            Sink sink = RequireSink(sinkId, SinkType.ObjectDetectionSink);
            return (ManagerWrapper.Instance.GetObjectDetectionConfThreshold(sinkId), ManagerWrapper.Instance.GetObjectDetectionNmsThreshold(sinkId),
                sink.ObjectDetectionModelId);
        }

        // object detector id -> the calibration last given to it; the native object detector has no getter to compare with
        private readonly Dictionary<int, CameraCalibrationResult> appliedObjectDetectionCalibrations = new();

        // Gives every AprilTag and object detector fed by this camera its saved calibration at the camera's current resolution: the tags'
        // poses and both kinds' yaw/pitch come from it, and an object detector's is published to the robot as its cameraIntrinsics.
        // A camera with none at that resolution leaves its detectors uncalibrated.
        public void RefreshDetectorCalibrations(int sourceId)
        {
            Source? source = SourceManager.Instance.GetSourceById(sourceId);
            if (CalibrationManager.KeyFor(source) == null) return; // only a camera (or a half of one) has a calibration to look up; a file source keeps what it was given
            CameraCalibrationResult calibration;
            try
            {
                CameraCalibrationResult? saved = CalibrationManager.Instance.GetForSource(sourceId);
                if (saved == null && source!.Type == SourceType.Crop) return; // a split half with no calibration of its own keeps any intrinsics it was given
                calibration = saved ?? new CameraCalibrationResult();
            }
            catch (Exception)
            {
                return; // the camera's mode cannot be read right now (it is still opening): the periodic check tries again
            }
            foreach (Sink sink in sinks.Where(s => s.Type == SinkType.ApriltagSink && s.Source?.Id == sourceId).ToList())
            {
                CameraCalibrationResult current = ManagerWrapper.Instance.GetApriltagDetectorCalibration(sink.Id);
                if (!SameCalibration(current, calibration)) ManagerWrapper.Instance.SetApriltagDetectorCalibration(sink.Id, calibration);
            }
            foreach (Sink sink in sinks.Where(s => s.Type == SinkType.ObjectDetectionSink && s.Source?.Id == sourceId).ToList())
            {
                if (appliedObjectDetectionCalibrations.TryGetValue(sink.Id, out CameraCalibrationResult? current) && SameCalibration(current, calibration)) continue;
                ManagerWrapper.Instance.SetObjectDetectionCalibration(sink.Id, calibration);
                appliedObjectDetectionCalibrations[sink.Id] = calibration;
            }
        }

        private static bool SameCalibration(CameraCalibrationResult a, CameraCalibrationResult b) =>
            a.fx == b.fx && a.fy == b.fy && a.cx == b.cx && a.cy == b.cy && a.imageWidth == b.imageWidth && a.imageHeight == b.imageHeight
            && a.distCoeffs.ToArray().AsSpan().SequenceEqual(b.distCoeffs.ToArray()); // distortion matters too: a mirror or quarter turn can change only its signs

        // A camera's mode is not always known the moment a detector is bound (a restart opens the camera in the background), so a slow
        // check also brings every camera-fed detector in line with the saved calibration of its camera's current resolution.
        private System.Threading.Timer? calibrationReconciler;
        private void StartCalibrationReconciler()
        {
            calibrationReconciler ??= new System.Threading.Timer(_ =>
            {
                try
                {
                    foreach (int sourceId in sinks.Where(s => (s.Type == SinkType.ApriltagSink || s.Type == SinkType.ObjectDetectionSink) && s.Source != null)
                                 .Select(s => s.Source!.Id).Distinct().ToList())
                        RefreshDetectorCalibrations(sourceId);
                }
                catch (Exception)
                {
                    // the sink list changed under the enumeration, or a camera is mid-restart: the next tick tries again
                }
            }, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        }

        // Re-applies the layout a detector was given after the native detector was rebuilt (backend switch, tuning, restart): the layout lives
        // in a file, the detector only in memory.
        private void ReloadFieldLayout(int sinkId)
        {
            string? path = FindFieldLayoutPath(sinkId);
            if (path != null) ManagerWrapper.Instance.LoadFieldLayout(sinkId, path);
        }

        // The field-layout file a detector was given (uploaded or copied for it), if any.
        private string? FindFieldLayoutPath(int sinkId)
        {
            string own = System.IO.Path.Combine(AppContext.BaseDirectory, "fieldLayouts", $"sink-{sinkId}.json");
            return System.IO.File.Exists(own) ? own : null;
        }

        // Copies a detector node: a new, stopped sink named "<name> copy" with the same configuration (tag size, backend, tuning, calibration,
        // field layout, or the same model). With copyBindings it is bound to the same source as the original. Only the two
        // detector types are copyable; the stream/record/NT outputs hang off nodes as badges and the stereo nodes need their own calibration.
        public int DuplicateSink(int sinkId, bool copyBindings)
        {
            Sink original = GetSinkById(sinkId) ?? throw Server.Web.ApiException.NotFound($"no sink with id {sinkId}");
            string name = original.Name + " copy";
            int newId;

            switch (original.Type)
            {
                case SinkType.ApriltagSink:
                {
                    double tagSize = ManagerWrapper.Instance.GetApriltagDetectorTagSize(sinkId);
                    CameraCalibrationResult calibration = ManagerWrapper.Instance.GetApriltagDetectorCalibration(sinkId);
                    ApriltagBackendKind backend = original.ApriltagBackend ?? ApriltagBackendKind.APRILTAG_BACKEND_CPU;
                    int nthreads = original.ApriltagThreads ?? ManagerWrapper.Instance.GetApriltagDetectorThreads(sinkId);
                    float quadDecimate = original.ApriltagQuadDecimate ?? ManagerWrapper.Instance.GetApriltagDetectorQuadDecimate(sinkId);
                    bool refineEdges = original.ApriltagRefineEdges ?? ManagerWrapper.Instance.GetApriltagDetectorRefineEdges(sinkId);
                    RefineEdgesMode refineMode = original.ApriltagRefineMode ?? ManagerWrapper.Instance.GetApriltagDetectorRefineMode(sinkId);

                    newId = ManagerWrapper.Instance.CreateApriltagDetector(calibration, tagSize, backend, 0, 0,
                        MakeTuning(nthreads, quadDecimate, refineEdges, refineMode, original.ApriltagAdvanced));
                    sinks.Add(NewApriltagSinkRecord(newId, name, tagSize, backend, nthreads, quadDecimate, refineEdges, refineMode, original.ApriltagAdvanced));

                    string? layout = FindFieldLayoutPath(sinkId);
                    if (layout != null)
                    {
                        // a private copy, so editing one node's layout never changes the other's
                        string copy = System.IO.Path.Combine(AppContext.BaseDirectory, "fieldLayouts", $"sink-{newId}.json");
                        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(copy)!);
                        System.IO.File.Copy(layout, copy, true);
                        ManagerWrapper.Instance.LoadFieldLayout(newId, copy);
                    }
                    break;
                }
                case SinkType.ObjectDetectionSink:
                    if (!original.ObjectDetectionModelId.HasValue)
                        throw Server.Web.ApiException.BadRequest("this object detection node predates model tracking and cannot be copied; create it again");
                    newId = AddObjectDetectionSink(name, original.ObjectDetectionModelId.Value,
                        original.ObjectDetectionConfThreshold, original.ObjectDetectionNmsThreshold);
                    if (original.ObjectTracking is ObjectTrackingDto copiedTracking) SetObjectDetectionTracking(newId, copiedTracking);
                    break;
                default:
                    throw Server.Web.ApiException.BadRequest($"{original.Type} nodes cannot be copied");
            }

            if (copyBindings && original.Source != null) BindSourceToSink(newId, original.Source.Id);
            DB.Instance.Save();
            return newId;
        }

        // which backend an existing ObjectDetectionSink runs (read-only)
        public string GetObjectDetectionSinkBackendName(int sinkId) => ManagerWrapper.Instance.GetObjectDetectionSinkBackendName(sinkId);

        // every sink bound (as its source) to sourceId; used to rebind downstream sinks after a detector is rebuilt
        public List<int> GetSinksBoundToSource(int sourceId)
        {
            return sinks.Where(s => s.Source != null && s.Source.Id == sourceId).Select(s => s.Id).ToList();
        }

        // creates a NetworkTablesSink that connects to a server via team number (e.g. 1234 ->
        // roboRIO mDNS/static IP resolution, exactly like a real driver station)
        public int AddNetworkTablesSinkForTeam(string name, int teamNumber, string rootTable, string clientIdentity)
        {
            int id = ManagerWrapper.Instance.CreateNetworkTablesSinkForTeam(teamNumber, rootTable, clientIdentity);
            sinks.Add(new Sink(id, name, SinkType.NetworkTablesSink));
            DB.Instance.Save();
            return id;
        }

        // creates a NetworkTablesSink that connects to an explicit server address - useful for
        // bench testing against a local NT4 server/Glass instance instead of a real robot
        public int AddNetworkTablesSinkForServer(string name, string serverAddress, int port, string rootTable, string clientIdentity)
        {
            int id = ManagerWrapper.Instance.CreateNetworkTablesSinkForServer(serverAddress, port, rootTable, clientIdentity);
            sinks.Add(new Sink(id, name, SinkType.NetworkTablesSink));
            DB.Instance.Save();
            return id;
        }

        // The native NetworkTablesSink for the device's saved NT settings (DeviceSettings), created under `id` when given.
        private int CreateNativeNetworkTablesSink(int? id)
        {
            NetworkTablesSettings nt = DeviceSettings.Instance.Data.NetworkTables;
            if (nt.Mode == "server")
            {
                return id.HasValue
                    ? ManagerWrapper.Instance.CreateNetworkTablesSinkForServer(id.Value, nt.ServerAddress ?? "", nt.Port, nt.RootTable, nt.ClientIdentity)
                    : ManagerWrapper.Instance.CreateNetworkTablesSinkForServer(nt.ServerAddress ?? "", nt.Port, nt.RootTable, nt.ClientIdentity);
            }
            if (nt.TeamNumber is not int team) throw Server.Web.ApiException.BadRequest("set a NetworkTables team number or server address in Settings first");
            return id.HasValue
                ? ManagerWrapper.Instance.CreateNetworkTablesSinkForTeam(id.Value, team, nt.RootTable, nt.ClientIdentity)
                : ManagerWrapper.Instance.CreateNetworkTablesSinkForTeam(team, nt.RootTable, nt.ClientIdentity);
        }

        // creates a NetworkTablesSink that connects the way the device's Settings say
        public int AddNetworkTablesSinkFromSettings(string name)
        {
            int id = CreateNativeNetworkTablesSink(null);
            sinks.Add(new Sink(id, name, SinkType.NetworkTablesSink));
            DB.Instance.Save();
            return id;
        }

        // DB.Load() restore path: the same id, connecting the way the saved Settings say
        public int RestoreNetworkTablesSink(Sink persisted)
        {
            int id = CreateNativeNetworkTablesSink(persisted.Id);
            sinks.Add(new Sink(id, persisted.Name, SinkType.NetworkTablesSink));
            return id;
        }

        // After the NT settings changed: rebuilds every NetworkTablesSink at its own id so they connect the new way, keeping each one's source binding
        // and whether it was running.
        public void ReapplyNetworkTablesSettings()
        {
            foreach (Sink sink in sinks.Where(s => s.Type == SinkType.NetworkTablesSink).ToList())
            {
                bool wasRunning = IsSinkRunning(sink.Id);
                int? sourceId = sink.Source?.Id;
                ManagerWrapper.Instance.DeleteSink(sink.Id);
                try
                {
                    CreateNativeNetworkTablesSink(sink.Id);
                }
                catch (Exception ex)
                {
                    // settings that cannot build a sink (no team number yet): drop the node's record instead of leaving a dead one
                    Console.WriteLine($"NetworkTablesSink {sink.Id} not rebuilt: {ex.Message}");
                    sinks.Remove(sink);
                    continue;
                }
                if (sourceId.HasValue) ManagerWrapper.Instance.BindSourceToSink(sourceId.Value, sink.Id);
                if (wasRunning) EnableSinkById(sink.Id);
                // the rebuilt sink has no camera aliases yet; the control service applied them to the old one
                NetworkTablesControlService.ForgetSink(sink.Id);
            }
            DB.Instance.Save();
        }

        public bool IsNetworkTablesSinkConnected(int sinkId)
        {
            return ManagerWrapper.Instance.IsNetworkTablesSinkConnected(sinkId);
        }

        public string GetNetworkTablesSinkStatus(int sinkId)
        {
            return ManagerWrapper.Instance.GetNetworkTablesSinkStatus(sinkId);
        }

        // --- Stereo depth ---

        // binds the explicit left/right roles of a stereo sink; BindSourceToSink is bind-order only, and swapping them flips the disparity sign
        public void BindStereoSourcesToSink(int sinkId, int leftSourceId, int rightSourceId)
        {
            var sink = sinks.FirstOrDefault(s => s.Id == sinkId);
            if (sink == null) throw new ArgumentException($"no sink with id {sinkId}");

            Source ResolveSource(int sourceId)
            {
                Source? s = SourceManager.Instance.GetSourceById(sourceId);
                if (s == null) {
                    // dual-role sink acting as its own source (see BindSourceToSink)
                    var sourceSink = sinks.FirstOrDefault(sk => sk.Id == sourceId && DualRoleSinkTypes.Contains(sk.Type));
                    if (sourceSink != null) s = new Source(sourceSink.Id, sourceSink.Name, SourceType.SinkOutput);
                }
                if (s == null) throw new Exception($"no source (or dual-role sink) with id {sourceId}");
                return s;
            }

            Source left = ResolveSource(leftSourceId);
            Source right = ResolveSource(rightSourceId);

            bool ok = ManagerWrapper.Instance.BindStereoSources(sinkId, leftSourceId, rightSourceId);
            if (!ok) throw new Exception($"BindStereoSources failed for sink {sinkId}");

            sink.Source = left;
            sink.Source2 = right;

            // only a SourceManager-tracked source has an enable/disable lifecycle to start here
            if (SourceManager.Instance.GetSourceById(leftSourceId) != null) SourceManager.Instance.EnableSourceById(leftSourceId);
            if (SourceManager.Instance.GetSourceById(rightSourceId) != null) SourceManager.Instance.EnableSourceById(rightSourceId);

            DB.Instance.Save();
        }

        // creates a StereoDepthNode with nothing bound; bind its left/right sources with BindStereoSourcesToSink.
        // `calibration` is a saved stereo calibration result.
        public int AddStereoDepthSink(string name, StereoDepthBackendKind backend, StereoCalibrationResult calibration,
            double minDepthMeters, double maxDepthMeters, int maxSkewUs, StereoFrameOutput frameOutput, int sgbmTilesX = 1, int sgbmTilesY = 1)
        {
            RequireFinite("minDepthMeters", minDepthMeters);
            RequireFinite("maxDepthMeters", maxDepthMeters);
            if (!(minDepthMeters > 0.0 && maxDepthMeters > minDepthMeters)) throw Server.Web.ApiException.BadRequest("minDepthMeters must be above 0 and below maxDepthMeters");
            // the native matcher clamps the grid to what the picture can hold (1 to 8 each way); keep what is saved within the same range
            sgbmTilesX = Math.Clamp(sgbmTilesX, 1, 8);
            sgbmTilesY = Math.Clamp(sgbmTilesY, 1, 8);
            int id;
            try
            {
                id = ManagerWrapper.Instance.CreateStereoDepthNode(backend, calibration, minDepthMeters, maxDepthMeters, maxSkewUs, frameOutput, sgbmTilesX, sgbmTilesY);
            }
            catch (Exception ex) when (ex is not Server.Web.ApiException)
            {
                // the native node refuses a malformed calibration (short rectification arrays, ...)
                throw Server.Web.ApiException.BadRequest(ex.Message);
            }
            sinks.Add(NewStereoDepthSinkRecord(id, name, backend, calibration, minDepthMeters, maxDepthMeters, maxSkewUs, frameOutput, sgbmTilesX, sgbmTilesY));
            DB.Instance.Save();
            return id;
        }

        private static Sink NewStereoDepthSinkRecord(int id, string name, StereoDepthBackendKind backend, StereoCalibrationResult calibration,
            double minDepthMeters, double maxDepthMeters, int maxSkewUs, StereoFrameOutput frameOutput, int sgbmTilesX = 1, int sgbmTilesY = 1) =>
            new Sink(id, name, SinkType.StereoDepthSink)
            {
                StereoDepthBackend = backend,
                StereoDepthCalibration = StereoCalibrationResultDto.From(calibration),
                StereoDepthMinMeters = minDepthMeters,
                StereoDepthMaxMeters = maxDepthMeters,
                StereoDepthMaxSkewUs = maxSkewUs,
                StereoDepthFrameOutput = frameOutput,
                StereoDepthSgbmTilesX = sgbmTilesX,
                StereoDepthSgbmTilesY = sgbmTilesY,
            };

        // DB.Load() restore path: recreates the StereoDepthSink at the same id from what its record kept; false for a record saved before the
        // configuration was kept (it cannot be rebuilt, and whatever was bound to it is skipped by the restore)
        public bool RestoreStereoDepthSink(Sink persisted)
        {
            if (persisted.StereoDepthBackend is not StereoDepthBackendKind backend || persisted.StereoDepthCalibration is not StereoCalibrationResultDto calibrationDto
                || persisted.StereoDepthMinMeters is not double minDepth || persisted.StereoDepthMaxMeters is not double maxDepth) return false;
            int maxSkewUs = persisted.StereoDepthMaxSkewUs ?? 0;
            StereoFrameOutput frameOutput = persisted.StereoDepthFrameOutput ?? default;
            StereoCalibrationResult calibration = calibrationDto.ToNative();
            int tilesX = persisted.StereoDepthSgbmTilesX ?? 1, tilesY = persisted.StereoDepthSgbmTilesY ?? 1; // a record saved before the setting existed matches the whole picture
            int id = ManagerWrapper.Instance.CreateStereoDepthNode(persisted.Id, backend, calibration, minDepth, maxDepth, maxSkewUs, frameOutput, tilesX, tilesY);
            sinks.Add(NewStereoDepthSinkRecord(id, persisted.Name, backend, calibration, minDepth, maxDepth, maxSkewUs, frameOutput, tilesX, tilesY));
            return true;
        }

        public string GetStereoDepthBackendName(int sinkId) => ManagerWrapper.Instance.GetStereoDepthBackendName(sinkId);
        public double GetStereoDepthValidFraction(int sinkId) => ManagerWrapper.Instance.GetStereoDepthValidFraction(sinkId);
        public double GetStereoDepthMedianDepthMeters(int sinkId) => ManagerWrapper.Instance.GetStereoDepthMedianDepthMeters(sinkId);

        // creates a DepthFusionNode; bind the detector with BindSourceToSink (it must consume the StereoDepthSink's rectified-left output),
        // then attach the depth source with AttachDepthFusionSource.
        public int AddDepthFusionSink(string name)
        {
            int id = ManagerWrapper.Instance.CreateDepthFusionNode();
            sinks.Add(new Sink(id, name, SinkType.DepthFusionSink));
            DB.Instance.Save();
            return id;
        }

        // attaches the StereoDepthSink whose depth grid a DepthFusionNode reads through a direct C++ reference (not serialised via SourceResult)
        public void AttachDepthFusionSource(int fusionSinkId, int stereoDepthSinkId)
        {
            bool ok = ManagerWrapper.Instance.SetDepthFusionDepthNode(fusionSinkId, stereoDepthSinkId);
            if (!ok) throw new Exception($"AttachDepthFusionSource failed for fusion sink {fusionSinkId} / depth sink {stereoDepthSinkId}");

            var sink = sinks.FirstOrDefault(s => s.Id == fusionSinkId);
            if (sink != null)
            {
                sink.DepthSourceId = stereoDepthSinkId;
                DB.Instance.Save();
            }
        }

        // detaches a DepthFusionNode's depth source (the inverse of AttachDepthFusionSource)
        public void DetachDepthFusionSource(int fusionSinkId)
        {
            if (!ManagerWrapper.Instance.ClearDepthFusionDepthNode(fusionSinkId))
                throw new Exception($"DetachDepthFusionSource failed: {fusionSinkId} is not a depth fusion sink");

            var sink = sinks.FirstOrDefault(s => s.Id == fusionSinkId);
            if (sink != null)
            {
                sink.DepthSourceId = null;
                DB.Instance.Save();
            }
        }

        // stop sink by id
        public void DisableSinkById(int id)
        {
            Source source = null;
            foreach (var sink in sinks)
            {
                if (sink.Id == id)
                {
                    if (sink.Source != null)
                    {
                        source = sink.Source;
                    }

                    ManagerWrapper.Instance.StopSinkById(id);
                    break;
                }
            }

            if (source != null)
            {
                bool isSourceUsed = false;
                foreach (var s in sinks)
                {
                    // another sink: the one being switched off is not a reason to keep its source capturing
                    if (s.Id != id && s.Source != null && s.Source.Id == source.Id)
                    {
                        isSourceUsed = true;
                        break;
                    }
                }

                if (!isSourceUsed)
                {
                    SourceManager.Instance.DisableSourceById(source.Id);
                }
            }
        }

        // start sink by id
        public void EnableSinkById(int id)
        {
            foreach (var sink in sinks)
            {
                if (sink.Id == id)
                {
                    if (sink.Source != null)
                    {
                        SourceManager.Instance.EnableSourceById(sink.Source.Id);
                    }

                    ManagerWrapper.Instance.StartSinkById(id);
                    return;
                }
            }
        }

        public void EnableAllSinks()
        {
            foreach (var sink in sinks)
            {
                if (sink.Source != null)
                {
                    SourceManager.Instance.EnableSourceById(sink.Source.Id);
                }

                ManagerWrapper.Instance.StartSinkById(sink.Id);
            }
        }

        public void UnbindSourceFromSink(int sinkId, int? sourceId = null)
        {
            foreach (var sink in sinks)
            {
                if (sink.Id == sinkId)
                {
                    if (sourceId.HasValue)
                    {
                        // one named source: a stereo node keeps the other camera
                        ManagerWrapper.Instance.UnbindSourceFromSink(sinkId, sourceId.Value);
                        if (sink.Source?.Id == sourceId.Value) { sink.Source = sink.Source2; sink.Source2 = null; }
                        else if (sink.Source2?.Id == sourceId.Value) sink.Source2 = null;
                    }
                    else
                    {
                        // every source: a stereo node has two, and the native call that takes no source id unbinds only the first
                        ManagerWrapper.Instance.UnbindAllSources(sinkId);
                        sink.Source = null;
                        sink.Source2 = null;
                    }
                    DB.Instance.Save();
                    break;
                }
            }
        }

        // ApriltagSink and ObjectDetectionSink are dual-role (natively both sink and source), so their id is a valid bind target,
        // but SourceManager's C# source list does not track them, so the source lookup yields null.
        private static readonly HashSet<SinkType> DualRoleSinkTypes = new HashSet<SinkType> {
            SinkType.ApriltagSink, SinkType.ObjectDetectionSink, SinkType.StereoDepthSink, SinkType.DepthFusionSink
        };

        public void BindSourceToSink(int sinkId, int sourceId)
        {
            foreach (var sink in sinks)
            {
                if (sink.Id == sinkId)
                {
                    Source? source = SourceManager.Instance.GetSourceById(sourceId);
                    bool isRealSource = source != null;
                    if (source == null)
                    {
                        var sourceSink = sinks.FirstOrDefault(s => s.Id == sourceId && DualRoleSinkTypes.Contains(s.Type));
                        if (sourceSink != null) source = new Source(sourceSink.Id, sourceSink.Name, SourceType.SinkOutput);
                    }
                    if (source == null) throw new Exception($"no source (or dual-role sink) with id {sourceId}");

                    sink.Source = source;
                    ManagerWrapper.Instance.BindSourceToSink(sourceId, sinkId);
                    // Only a SourceManager-tracked source has an enable/disable lifecycle here; a dual-role sink is toggled via EnableSinkById.
                    if (isRealSource) SourceManager.Instance.EnableSourceById(source.Id);
                    if (isRealSource) RefreshDetectorCalibrations(source.Id);
                    StartCalibrationReconciler();
                    DB.Instance.Save();
                    break;
                }
            }
        }

        public bool IsSinkRunning(int id)
        {
            return ManagerWrapper.Instance.IsSinkActive(id);
        }

        // detection nodes and recordings a robot or the UI can switch off; the ones switched off stay off after a restart
        private readonly HashSet<int> disabledNodes = new HashSet<int>();

        private static bool HasSavedEnabledState(SinkType type) =>
            type == SinkType.ApriltagSink || type == SinkType.ObjectDetectionSink || type == SinkType.RecordSink;

        public bool IsNodeDisabled(int id) { lock (disabledNodes) return disabledNodes.Contains(id); }

        // the saved disabled nodes that still exist
        public List<int> GetDisabledNodeIds()
        {
            lock (disabledNodes) return disabledNodes.Where(id => sinks.Any(s => s.Id == id)).OrderBy(id => id).ToList();
        }

        public void RestoreDisabledNodes(IEnumerable<int> ids)
        {
            lock (disabledNodes) { disabledNodes.Clear(); foreach (int id in ids) disabledNodes.Add(id); }
        }

        // Starts or stops a sink and, for a detection node, remembers the choice across restarts.
        public void SetSinkEnabled(int id, bool enabled)
        {
            Sink sink = GetSinkById(id) ?? throw Server.Web.ApiException.NotFound($"no sink with id {id}");
            if (enabled) EnableSinkById(id);
            else DisableSinkById(id);
            if (HasSavedEnabledState(sink.Type))
            {
                lock (disabledNodes) { if (enabled) disabledNodes.Remove(id); else disabledNodes.Add(id); }
            }
            DB.Instance.Save();
        }
    }
}
