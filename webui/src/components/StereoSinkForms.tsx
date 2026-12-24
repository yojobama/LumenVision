import React, { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../services/ApiService';
import { useSnapshot } from '../hooks/StateContext';
import { useToast } from '../contexts/ToastContext';
import { sinkTypeName, sourceTypeName } from '../graph/model';
import { Button, Field, Input, Select } from './ui';
import { CameraSelect } from './CameraSelect';
import type { StoredStereoCalibration } from '../types';
import { StereoDepthBackendKind, StereoFrameOutput, STEREO_BACKEND_LABELS, STEREO_FRAME_OUTPUT_LABELS } from '../types';

// A camera, or one half of a split side-by-side camera (a crop source), can be one eye of a stereo pair.
const EyeSelect: React.FC<{ label: string; hint?: string; value: number | ''; onChange: (id: number | '') => void }> = ({ label, hint, value, onChange }) => {
  const { snapshot } = useSnapshot();
  const sources = (snapshot?.Sources ?? []).map(s => ({ id: s.Id, name: s.Name, type: sourceTypeName(s.Type).toLowerCase() }));
  return <CameraSelect sources={sources} value={value} onChange={onChange} label={label} hint={hint} includeSplitHalves />;
};

// Creates a stereo depth sink bound to a left and a right camera. The pair is calibrated in the Calibration tab first.
export const StereoDepthForm: React.FC<{ onDone: () => void }> = ({ onDone }) => {
  const toast = useToast();
  const [saved, setSaved] = useState<StoredStereoCalibration[]>([]);
  const [name, setName] = useState('Stereo Depth');
  const [backend, setBackend] = useState<number>(StereoDepthBackendKind.SGBM);
  const [frameOutput, setFrameOutput] = useState<number>(StereoFrameOutput.DEPTH_COLORMAP);
  const [minDepth, setMinDepth] = useState(0.5);
  const [maxDepth, setMaxDepth] = useState(6.0);
  const [maxSkewUs, setMaxSkewUs] = useState(33000);
  const [tilesX, setTilesX] = useState(1);
  const [tilesY, setTilesY] = useState(1);
  const [calibrationIndex, setCalibrationIndex] = useState<number | ''>('');
  const [left, setLeft] = useState<number | ''>('');
  const [right, setRight] = useState<number | ''>('');
  const [busy, setBusy] = useState(false);

  useEffect(() => { api.getSavedStereoCalibrations().then(setSaved).catch(() => setSaved([])); }, []);

  const create = async () => {
    if (!left || !right) { toast('Select both cameras first', 'error'); return; }
    const calibration = calibrationIndex === '' ? undefined : saved[calibrationIndex]?.Result;
    if (!calibration || !calibration.Q?.length || calibration.BaselineMeters <= 0) {
      toast('Select a stereo calibration that has been run', 'error');
      return;
    }
    setBusy(true);
    try {
      const id = await api.createStereoDepthSink({ name, backend, minDepthMeters: minDepth, maxDepthMeters: maxDepth, maxSkewUs, frameOutput, calibration, sgbmTilesX: tilesX, sgbmTilesY: tilesY });
      await api.bindStereoDepthSources(id, left, right);
      toast(`Stereo depth sink #${id} created`, 'success');
      onDone();
    } catch (e) {
      toast(`Failed to create the stereo depth sink: ${e}`, 'error');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-3">
      <p className="text-sm text-gray-500 dark:text-gray-400">
        Calibrate the pair first in the <Link to="/calibration" className="text-blue-600 underline">Calibration tab</Link>; a depth sink made from an
        uncalibrated pair produces an empty depth map.
      </p>
      <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
        <Field label="Name" hint="What this sink is called in the graph and to robot code."><Input value={name} onChange={e => setName(e.target.value)} /></Field>
        <Field label="Calibration" hint="The saved stereo calibration for exactly this pair of cameras at the resolution they run at. Use one with an epipolar error under 0.5 px.">
          <Select value={calibrationIndex} onChange={e => setCalibrationIndex(e.target.value ? Number(e.target.value) : '')}>
            <option value="">Select a saved calibration…</option>
            {saved.map((c, i) => (
              <option key={i} value={i}>{c.Result.ImageWidth}×{c.Result.ImageHeight} · epipolar {c.Result.EpipolarRms.toFixed(3)}px · {new Date(c.CalibratedAtUnixMs).toLocaleDateString()}</option>
            ))}
          </Select>
        </Field>
        <EyeSelect label="Left camera" hint="The camera on the left, as seen from behind them. One half of a split side-by-side camera works too." value={left} onChange={setLeft} />
        <EyeSelect label="Right camera" hint="The camera on the right. Swapping left and right makes the depth wrong, so match the calibration." value={right} onChange={setRight} />
        <Field label="Backend" hint="How depth is computed. SGBM matches the two pictures in software and works anywhere. The codec options read the motion vectors of a video encoder, which is much cheaper on the board; Auto picks the best one that is available.">
          <Select value={backend} onChange={e => setBackend(Number(e.target.value))}>
            {Object.entries(STEREO_BACKEND_LABELS).map(([v, label]) => <option key={v} value={v}>{label}</option>)}
          </Select>
        </Field>
        <Field label="Output frame" hint="The picture this sink publishes: a colour map of depth, the rectified left picture (bind a detector to it for depth fusion), or the colour map blended over the left picture.">
          <Select value={frameOutput} onChange={e => setFrameOutput(Number(e.target.value))}>
            {Object.entries(STEREO_FRAME_OUTPUT_LABELS).map(([v, label]) => <option key={v} value={v}>{label}</option>)}
          </Select>
        </Field>
        <Field label="Min depth (m)" hint="The nearest distance to measure. Closer things come out empty. A larger value is faster, because it shortens the search for matches."><Input type="number" step="0.1" value={minDepth} onChange={e => setMinDepth(Number(e.target.value))} /></Field>
        <Field label="Max depth (m)" hint="The farthest distance to measure; farther things come out empty. A tighter range gives a cleaner picture."><Input type="number" step="0.1" value={maxDepth} onChange={e => setMaxDepth(Number(e.target.value))} /></Field>
        <Field label="Max capture skew (µs)" hint="The largest gap in capture time between the two cameras that still counts as the same moment. 33000 is one frame at 30 fps. Raise it if pairs are being dropped; lower it if the robot moves fast."><Input type="number" value={maxSkewUs} onChange={e => setMaxSkewUs(Number(e.target.value))} /></Field>
        {backend === StereoDepthBackendKind.SGBM && (
          <>
            <Field label="Matching tiles across" hint="SGBM only. Splits the picture into this many columns of tiles, matched at the same time on separate cores, so a frame is ready sooner on the board's many cores and each matcher needs less memory. The total work is not smaller (tiles overlap a little). 1 matches the whole picture at once; up to 8.">
              <Input type="number" min={1} max={8} step={1} value={tilesX} onChange={e => setTilesX(Math.min(8, Math.max(1, Math.round(Number(e.target.value)) || 1)))} />
            </Field>
            <Field label="Matching tiles down" hint="SGBM only. The same, in rows of tiles. On a 12-core PC 4 across by 2 down was about 1.7 times faster than 1 by 1, while 2 by 2 gained nothing, so try a few and watch the frame time. Very small tiles are skipped automatically.">
              <Input type="number" min={1} max={8} step={1} value={tilesY} onChange={e => setTilesY(Math.min(8, Math.max(1, Math.round(Number(e.target.value)) || 1)))} />
            </Field>
          </>
        )}
      </div>
      <div className="flex justify-end"><Button variant="primary" disabled={busy} onClick={create}>Create stereo depth sink</Button></div>
    </div>
  );
};

// Creates a depth fusion sink: a detector's boxes plus a stereo depth grid give a real-world distance per detection.
export const DepthFusionForm: React.FC<{ onDone: () => void }> = ({ onDone }) => {
  const toast = useToast();
  const { snapshot } = useSnapshot();
  const sinks = snapshot?.Sinks ?? [];
  const detectors = sinks.filter(s => ['ApriltagSink', 'ObjectDetectionSink'].includes(sinkTypeName(s.Sink.Type)));
  const depthSinks = sinks.filter(s => sinkTypeName(s.Sink.Type) === 'StereoDepthSink');
  const [name, setName] = useState('Depth Fusion');
  const [detectorId, setDetectorId] = useState<number | ''>('');
  const [depthSinkId, setDepthSinkId] = useState<number | ''>('');
  const [busy, setBusy] = useState(false);

  const create = async () => {
    if (!detectorId || !depthSinkId) { toast('Select a detector and a stereo depth sink', 'error'); return; }
    setBusy(true);
    try {
      // the detector must read the depth sink's rectified-left output so its box pixels index the depth grid
      await api.bindSinkToSource(detectorId, depthSinkId);
      const id = await api.createDepthFusionSink(name);
      await api.bindSinkToSource(id, detectorId);
      await api.attachDepthFusionSource(id, depthSinkId);
      toast(`Depth fusion sink #${id} created`, 'success');
      onDone();
    } catch (e) {
      toast(`Failed to create the depth fusion sink: ${e}`, 'error');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="space-y-3">
      <p className="text-sm text-gray-500 dark:text-gray-400">
        Reports a detection's distance and bearing, not only its pixel box. The chosen detector is rebound onto the depth sink's rectified-left output.
      </p>
      <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
        <Field label="Name"><Input value={name} onChange={e => setName(e.target.value)} /></Field>
        <Field label="Detector">
          <Select value={detectorId} onChange={e => setDetectorId(e.target.value ? Number(e.target.value) : '')}>
            <option value="">Select a detector…</option>
            {detectors.map(s => <option key={s.Sink.Id} value={s.Sink.Id}>{s.Sink.Name} (#{s.Sink.Id})</option>)}
          </Select>
        </Field>
        <Field label="Stereo depth sink">
          <Select value={depthSinkId} onChange={e => setDepthSinkId(e.target.value ? Number(e.target.value) : '')}>
            <option value="">Select a stereo depth sink…</option>
            {depthSinks.map(s => <option key={s.Sink.Id} value={s.Sink.Id}>{s.Sink.Name} (#{s.Sink.Id})</option>)}
          </Select>
        </Field>
      </div>
      <div className="flex justify-end"><Button variant="primary" disabled={busy} onClick={create}>Create depth fusion sink</Button></div>
    </div>
  );
};
