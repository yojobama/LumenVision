import React, { useEffect, useState, useCallback, useRef } from 'react';
import { useParams, useNavigate, Navigate } from 'react-router-dom';
import { ArrowLeft, Camera, CheckCircle, XCircle, Trash2, Play, RefreshCw, Layers } from 'lucide-react';
import { api } from '../services/ApiService';
import { CoverageHeatmap } from '../components/CoverageHeatmap';
import { StreamView } from '../components/StreamView';
import { useCalibrationSession } from '../hooks/useCalibrationSession';
import { usePolling } from '../hooks/usePolling';
import { useToast } from '../contexts/ToastContext';
import { Button, Card, Page, Spinner } from '../components/ui';
import type { CameraCalibrationResult, StereoCalibrationResult, CalibrationCoverage } from '../types';
import { EPIPOLAR_RMS_GATE } from '../types';

// pass/fail threshold for mono reprojection RMS (<0.5px very good, <1.0px acceptable)
const MONO_RMS_GATE = 1.0;

// What differs between the two wizards; everything else (capture, run, result, layout) is shared.
const MODES = {
  camera: { kind: 'camera' as const, title: 'Camera calibration', icon: Camera, unit: 'snapshot', captureLabel: 'Capture snapshot', minimum: 4 },
  stereo: { kind: 'stereo' as const, title: 'Stereo calibration', icon: Layers, unit: 'pair', captureLabel: 'Capture pair', minimum: 8 },
};

// Capture, run and result for a calibration session started from the Calibration tab.
export const CalibrationWizardPage: React.FC<{ mode: 'camera' | 'stereo' }> = ({ mode }) => {
  const m = MODES[mode];
  const onToast = useToast();
  const { sessionId } = useParams<{ sessionId: string }>();
  const navigate = useNavigate();
  const id = Number(sessionId);
  const state = useCalibrationSession(id, m.kind);

  const [count, setCount] = useState(0);
  const [coverage, setCoverage] = useState<CalibrationCoverage | null>(null);
  const [coverageRight, setCoverageRight] = useState<CalibrationCoverage | null>(null);
  const [result, setResult] = useState<CameraCalibrationResult | StereoCalibrationResult | null>(null);
  const [busy, setBusy] = useState(false);
  const ready = state.status === 'ready';

  // The coverage maps (every saved pair's corners, for both eyes) only change when a pair is saved, removed or cleared, so the 2 s poll asks for the count alone
  // and fetches the maps when it changed. `force` (a capture, a clear, the first load, the Refresh button) always fetches them.
  const lastCount = useRef<number | null>(null);
  const refresh = useCallback(async (force = true) => {
    try {
      const n = await api.getCalibrationCount(id);
      setCount(n);
      if (!force && n === lastCount.current) return;
      lastCount.current = n;
      if (mode === 'stereo') {
        const [left, right] = await Promise.all([api.getCalibrationCoverage(id, 'left'), api.getCalibrationCoverage(id, 'right')]);
        setCoverage(left); setCoverageRight(right);
      } else {
        setCoverage(await api.getCalibrationCoverage(id));
      }
    } catch {
      onToast('Failed to refresh calibration state', 'error');
    }
  }, [id, mode, onToast]);

  useEffect(() => { if (ready) refresh(true); }, [ready, refresh]);
  usePolling(() => refresh(false), 2000, ready);

  if (state.status === 'missing') return <Navigate to="/calibration" replace />;
  if (state.status === 'loading') return <Spinner label="Loading calibration session" />;

  const plural = (n: number) => `${n} ${m.unit}${n === 1 ? '' : 's'}`;

  const capture = async () => {
    try {
      const saved = await api.saveCalibrationDetection(id);
      if (!saved) {
        onToast(mode === 'stereo' ? 'No matched checkerboard pair yet - check both eyes see the board' : 'No board detected in the latest frame - check the board is visible', 'error');
        return;
      }
      await refresh();
      onToast(`${m.unit[0].toUpperCase()}${m.unit.slice(1)} saved`, 'success');
    } catch {
      onToast(`Failed to save the ${m.unit}`, 'error');
    }
  };

  const clearAll = async () => {
    try {
      await api.clearCalibrationEntries(id);
      await refresh();
      onToast(`${m.unit[0].toUpperCase()}${m.unit.slice(1)}s cleared`, 'info');
    } catch {
      onToast(`Failed to clear the ${m.unit}s`, 'error');
    }
  };

  const run = async () => {
    setBusy(true);
    try {
      if (mode === 'stereo') {
        const r = await api.runStereoCalibration(id);
        setResult(r);
        const ok = r.EpipolarRms < EPIPOLAR_RMS_GATE;
        onToast(`Calibration saved: epipolar error ${r.EpipolarRms.toFixed(3)}px ${ok ? '(good)' : '(too high - recapture more pairs)'}`, ok ? 'success' : 'error');
      } else {
        const r = await api.runCameraCalibration(id);
        setResult(r);
        const ok = r.Rms < MONO_RMS_GATE;
        onToast(`Calibration saved: error ${r.Rms.toFixed(3)}px ${ok ? '(good)' : '(high - capture more varied snapshots)'}`, ok ? 'success' : 'error');
      }
    } catch {
      onToast(`Calibration failed - need at least ${m.minimum} ${m.unit}s`, 'error');
    } finally {
      setBusy(false);
    }
  };

  const passed = result == null ? null : 'EpipolarRms' in result ? result.EpipolarRms < EPIPOLAR_RMS_GATE : result.Rms < MONO_RMS_GATE;
  const summary = result == null ? '' : 'EpipolarRms' in result
    ? `epipolar error ${result.EpipolarRms.toFixed(3)}px · stereo error ${result.StereoRms.toFixed(3)} · baseline ${result.BaselineMeters.toFixed(3)} m`
    : `reprojection error ${result.Rms.toFixed(3)}px · fx ${result.Fx.toFixed(1)} · fy ${result.Fy.toFixed(1)} · cx ${result.Cx.toFixed(1)} · cy ${result.Cy.toFixed(1)} · ${result.ImageWidth}×${result.ImageHeight}`;
  const Icon = m.icon;

  return (
    <Page width="narrow">
      <div className="flex items-center gap-3">
        <Button onClick={() => navigate('/calibration')} aria-label="Back to the Calibration tab"><ArrowLeft className="w-5 h-5" aria-hidden="true" /></Button>
        <div>
          <h1 className="text-xl font-bold text-gray-900 dark:text-white flex items-center gap-2"><Icon className="w-5 h-5" aria-hidden="true" />{m.title}</h1>
          <p className="text-sm text-gray-500 dark:text-gray-400">Session #{id}</p>
        </div>
      </div>

      <Card title={`1. Capture ${m.unit}s`}>
        {mode === 'stereo' ? (
          <>
            <p className="text-xs text-gray-500 dark:text-gray-400 mb-3">Left eye on the left, right eye on the right; each shows its own detection state.</p>
            <StreamView sinkId={state.session.PreviewSinkId} sourceId={null} createFallback={() => api.createCalibrationPreviewFallback(id)} onStop={() => {}} onError={() => onToast('Preview error', 'error')} />
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4 mt-4">
              <div><p className="text-xs text-gray-500 dark:text-gray-400 mb-1">Left coverage</p><CoverageHeatmap coverage={coverage} /></div>
              <div><p className="text-xs text-gray-500 dark:text-gray-400 mb-1">Right coverage</p><CoverageHeatmap coverage={coverageRight} /></div>
            </div>
          </>
        ) : (
          <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
            <StreamView sinkId={state.session.PreviewSinkId} sourceId={null} createFallback={() => api.createCalibrationPreviewFallback(id)} onStop={() => {}} onError={() => onToast('Preview error', 'error')} />
            <CoverageHeatmap coverage={coverage} />
          </div>
        )}
        <div className="flex items-center gap-2 mt-4">
          <Button variant="primary" onClick={capture}>{m.captureLabel}</Button>
          <Button variant="danger" onClick={clearAll} className="gap-1"><Trash2 className="w-4 h-4" aria-hidden="true" />Clear all</Button>
          <span className="text-sm text-gray-600 dark:text-gray-400 ml-auto">{plural(count)} saved (need {m.minimum}+)</span>
        </div>
      </Card>

      <Card title="2. Run and save">
        {mode === 'stereo' && (
          <p className="text-xs text-gray-500 dark:text-gray-400 mb-3">
            The epipolar error must be under {EPIPOLAR_RMS_GATE}px for a stereo depth sink to produce useful output; the stereo error alone does not predict this.
          </p>
        )}
        <Button variant="primary" disabled={busy || count < m.minimum} onClick={run}><Play className="w-4 h-4" aria-hidden="true" />{busy ? 'Calibrating, this can take a minute…' : 'Run calibration'}</Button>
        {result && (
          <div role="status" className="mt-4 flex items-center gap-2">
            {passed ? <CheckCircle className="w-5 h-5 text-green-500" aria-hidden="true" /> : <XCircle className="w-5 h-5 text-red-500" aria-hidden="true" />}
            <span className="text-sm text-gray-700 dark:text-gray-300">{passed ? 'Good: ' : 'Too high: '}{summary}</span>
          </div>
        )}
        <div className="flex items-center gap-2 mt-4">
          <Button size="sm" variant="ghost" onClick={() => refresh(true)}><RefreshCw className="w-3 h-3" aria-hidden="true" />Refresh</Button>
          <Button size="sm" variant="ghost" onClick={() => navigate('/calibration')}>Finish</Button>
        </div>
      </Card>
    </Page>
  );
};
