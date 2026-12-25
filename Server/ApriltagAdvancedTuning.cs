namespace Server
{
    // the Vulkan-only options as one query-string group (see ApriltagAdvancedTuning)
    public class VulkanDetectorOptions
    {
        public bool? HullQuad { get; set; }
        public bool? Polish { get; set; }
        public bool? SmallTagRescue { get; set; }
        public ApriltagModeKind? Mode { get; set; }
        public int? PipelineDepth { get; set; }
        public bool? TrackingAsync { get; set; }
        [System.ComponentModel.DataAnnotations.DisplayFormat(ConvertEmptyStringToNull = false)] // levels= clears a saved list
        public string? Levels { get; set; }
    }

    // The AprilTag detector knobs beyond threads/decimation/refine (see LumenCore's ApriltagTuning): tag family, blur, hamming limit, decision-margin
    // cutoff, pose iterations and the single-/multi-tag toggles. A null member means the detector's default, so records saved before a knob existed
    // load unchanged. Persisted as one nested object on a Sink.
    public class ApriltagAdvancedTuning
    {
        public ApriltagFamilyKind? Family { get; set; }
        public float? QuadSigma { get; set; }
        public int? MaxHamming { get; set; }
        public float? DecisionMargin { get; set; }
        public int? PoseIterations { get; set; }
        public bool? MultiTag { get; set; }
        public bool? SingleTagPose { get; set; }
        // Vulkan backend only: index into the Vulkan device list (ManagerWrapper.GetApriltagGpuDevices); null picks the best device automatically
        public int? GpuDevice { get; set; }
        // Vulkan backend only: quads whose decision margin before edge refinement is below this many grey levels skip refinement; null or 0 refines every quad
        public float? ProbeMargin { get; set; }
        // Vulkan backend only: the quad search's blob filters (grey levels for an edge, pixels for a cluster, smallest tag side in pixels); null or 0 keeps the library's defaults
        public int? MinWhiteBlackDiff { get; set; }
        public int? MinClusterPixels { get; set; }
        public int? MinTagPixels { get; set; }
        // Vulkan backend only (see LumenCore's ApriltagTuning): convex-hull quads, appearance polish, small-tag rescue, how frames are processed, and
        // the multi-level list ("D[b][:min-max];..."); null keeps each off / synchronous
        public bool? HullQuad { get; set; }
        public bool? Polish { get; set; }
        public bool? SmallTagRescue { get; set; }
        public ApriltagModeKind? Mode { get; set; }
        public int? PipelineDepth { get; set; }
        public bool? TrackingAsync { get; set; }
        public string? Levels { get; set; }

        // true when every member is the default
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsDefault => !Family.HasValue && !QuadSigma.HasValue && !MaxHamming.HasValue && !DecisionMargin.HasValue
            && !PoseIterations.HasValue && !MultiTag.HasValue && !SingleTagPose.HasValue && !GpuDevice.HasValue && !ProbeMargin.HasValue
            && !MinWhiteBlackDiff.HasValue && !MinClusterPixels.HasValue && !MinTagPixels.HasValue
            && !HullQuad.HasValue && !Polish.HasValue && !SmallTagRescue.HasValue && !Mode.HasValue && !PipelineDepth.HasValue
            && !TrackingAsync.HasValue && Levels == null;

        // the members set here carried onto a native tuning
        public void ApplyTo(ApriltagTuning tuning)
        {
            if (Family.HasValue) tuning.family = Family.Value;
            if (QuadSigma.HasValue) tuning.quadSigma = QuadSigma.Value;
            if (MaxHamming.HasValue) tuning.maxHamming = MaxHamming.Value;
            if (DecisionMargin.HasValue) tuning.decisionMargin = DecisionMargin.Value;
            if (PoseIterations.HasValue) tuning.poseIterations = PoseIterations.Value;
            if (MultiTag.HasValue) tuning.multiTag = MultiTag.Value;
            if (SingleTagPose.HasValue) tuning.singleTagPose = SingleTagPose.Value;
            if (GpuDevice.HasValue) tuning.gpuDevice = GpuDevice.Value;
            if (ProbeMargin.HasValue) tuning.probeMargin = ProbeMargin.Value;
            if (MinWhiteBlackDiff.HasValue) tuning.minWhiteBlackDiff = MinWhiteBlackDiff.Value;
            if (MinClusterPixels.HasValue) tuning.minClusterPixels = MinClusterPixels.Value;
            if (MinTagPixels.HasValue) tuning.minTagPixels = MinTagPixels.Value;
            if (HullQuad.HasValue) tuning.hullQuad = HullQuad.Value;
            if (Polish.HasValue) tuning.polish = Polish.Value;
            if (SmallTagRescue.HasValue) tuning.smallTagRescue = SmallTagRescue.Value;
            if (Mode.HasValue) tuning.mode = Mode.Value;
            if (PipelineDepth.HasValue) tuning.pipelineDepth = PipelineDepth.Value;
            if (TrackingAsync.HasValue) tuning.trackingAsync = TrackingAsync.Value;
            if (Levels != null) tuning.levels = Levels;
        }

        // these members where set, otherwise `other`'s
        public ApriltagAdvancedTuning MergedOver(ApriltagAdvancedTuning? other) => new()
        {
            Family = Family ?? other?.Family,
            QuadSigma = QuadSigma ?? other?.QuadSigma,
            MaxHamming = MaxHamming ?? other?.MaxHamming,
            DecisionMargin = DecisionMargin ?? other?.DecisionMargin,
            PoseIterations = PoseIterations ?? other?.PoseIterations,
            MultiTag = MultiTag ?? other?.MultiTag,
            SingleTagPose = SingleTagPose ?? other?.SingleTagPose,
            GpuDevice = GpuDevice ?? other?.GpuDevice,
            ProbeMargin = ProbeMargin ?? other?.ProbeMargin,
            MinWhiteBlackDiff = MinWhiteBlackDiff ?? other?.MinWhiteBlackDiff,
            MinClusterPixels = MinClusterPixels ?? other?.MinClusterPixels,
            MinTagPixels = MinTagPixels ?? other?.MinTagPixels,
            HullQuad = HullQuad ?? other?.HullQuad,
            Polish = Polish ?? other?.Polish,
            SmallTagRescue = SmallTagRescue ?? other?.SmallTagRescue,
            Mode = Mode ?? other?.Mode,
            PipelineDepth = PipelineDepth ?? other?.PipelineDepth,
            TrackingAsync = TrackingAsync ?? other?.TrackingAsync,
            Levels = Levels ?? other?.Levels,
        };

        // the multi-level list LumenCore's ParseApriltagLevels accepts: up to 4 "D[b][:min-max]" entries, D 1..8 and max 0 or at least min
        public static bool IsValidLevels(string levels)
        {
            if (levels.Length == 0) return true;
            var entries = (levels.EndsWith(';') ? levels[..^1] : levels).Split(';');
            return entries.Length <= 4 && entries.All(entry =>
            {
                var match = System.Text.RegularExpressions.Regex.Match(entry, "^[1-8]b?(?::([0-9]{1,6})-([0-9]{1,6}))?$");
                if (!match.Success) return false;
                if (!match.Groups[1].Success) return true;
                int min = int.Parse(match.Groups[1].Value), max = int.Parse(match.Groups[2].Value);
                return max == 0 || max >= min;
            });
        }

        public ApriltagAdvancedTuning Clone() => (ApriltagAdvancedTuning)MemberwiseClone();

        // from optional query parameters; null when none was given
        public static ApriltagAdvancedTuning? FromQuery(ApriltagFamilyKind? family, float? quadSigma, int? maxHamming, float? decisionMargin,
            int? poseIterations, bool? multiTag, bool? singleTagPose, int? gpuDevice = null, float? probeMargin = null,
            int? minWhiteBlackDiff = null, int? minClusterPixels = null, int? minTagPixels = null,
            VulkanDetectorOptions? vulkan = null)
        {
            var tuning = new ApriltagAdvancedTuning
            {
                Family = family, QuadSigma = quadSigma, MaxHamming = maxHamming, DecisionMargin = decisionMargin,
                PoseIterations = poseIterations, MultiTag = multiTag, SingleTagPose = singleTagPose, GpuDevice = gpuDevice, ProbeMargin = probeMargin,
                MinWhiteBlackDiff = minWhiteBlackDiff, MinClusterPixels = minClusterPixels, MinTagPixels = minTagPixels,
                HullQuad = vulkan?.HullQuad, Polish = vulkan?.Polish, SmallTagRescue = vulkan?.SmallTagRescue, Mode = vulkan?.Mode,
                PipelineDepth = vulkan?.PipelineDepth, TrackingAsync = vulkan?.TrackingAsync, Levels = vulkan?.Levels,
            };
            return tuning.IsDefault ? null : tuning;
        }
    }
}
