import React, { useEffect, useState } from 'react';
import { Wifi, WifiOff, Circle, Square } from 'lucide-react';
import { useSnapshot } from '../hooks/StateContext';
import { api } from '../services/ApiService';
import { sinkTypeName } from '../graph/model';
import { Button } from './ui';
import type { NetworkTablesStatus } from '../types';

// Per-camera FPS, latency, detector, NT4 and recording state, with one button that starts or stops every recording
// (the same SinkManager.SetAllRecording the robot triggers over NT).
export const CamerasTable: React.FC = () => {
  const { snapshot } = useSnapshot();
  const [nt4Status, setNt4Status] = useState<Record<number, NetworkTablesStatus>>({});
  const [togglingRecording, setTogglingRecording] = useState(false);

  useEffect(() => {
    if (!snapshot) return;
    const nt4Sinks = snapshot.Sinks.filter(s => sinkTypeName(s.Sink.Type) === 'NetworkTablesSink');
    let cancelled = false;
    Promise.all(nt4Sinks.map(async s => {
      try {
        const status = await api.getNetworkTablesStatus(s.Sink.Id);
        return [s.Sink.Id, status] as const;
      } catch {
        return null;
      }
    })).then(results => {
      if (cancelled) return;
      const next: Record<number, NetworkTablesStatus> = {};
      for (const r of results) if (r) next[r[0]] = r[1];
      setNt4Status(next);
    });
    return () => { cancelled = true; };
    // re-fetch when the sink topology changes; the interval covers connection-state changes
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [snapshot?.Sinks.length]);

  if (!snapshot) return null;

  // per camera: find the bound detection sink and the NetworkTablesSink bound to its output;
  // the recordSink is bound directly to the raw source
  const rows = snapshot.Sources.map(source => {
    // the detector is a running detection sink bound to the camera, else any; the WebRTC/MJPEG preview sinks bound to it are not detectors
    const isDetector = (s: (typeof snapshot.Sinks)[number]) => ['ApriltagSink', 'ObjectDetectionSink'].includes(sinkTypeName(s.Sink.Type));
    const detectors = snapshot.Sinks.filter(s => isDetector(s) && s.Sink.Source?.Id === source.Id);
    const detector = detectors.find(s => s.IsRunning) ?? detectors[0];
    // a NetworkTablesSink publishes every detector, so any one of them carries this camera's results
    const nt4Sink = detector ? snapshot.Sinks.find(s => sinkTypeName(s.Sink.Type) === 'NetworkTablesSink') : undefined;
    const recordSink = snapshot.Sinks.find(s => sinkTypeName(s.Sink.Type) === 'RecordSink' && s.Sink.Source?.Id === source.Id);
    const stats = snapshot.NodeStats[String(source.Id)];
    const status = nt4Sink ? nt4Status[nt4Sink.Sink.Id] : undefined;
    return { source, detector, nt4Sink, recordSink, stats, status };
  });

  // one button for every camera; logic lives in SinkManager.SetAllRecording, the same code robot
  // code triggers over NT (<root>/config/recording)
  const anyRecording = rows.some(r => r.recordSink?.IsRunning);
  const toggleAllRecording = async () => {
    setTogglingRecording(true);
    try {
      await api.setAllRecording(!anyRecording);
    } finally {
      setTogglingRecording(false);
    }
  };

  return (
    <div className="space-y-3">
      <div className="flex items-center justify-between">
        <h2 className="text-xl font-bold text-gray-900 dark:text-white">Cameras</h2>
        <Button variant={anyRecording ? 'danger' : 'secondary'} onClick={toggleAllRecording} disabled={togglingRecording || rows.length === 0} className="gap-2">
          {anyRecording ? <Square className="w-4 h-4" aria-hidden="true" /> : <Circle className="w-4 h-4" aria-hidden="true" />}
          {anyRecording ? 'Stop recording' : 'Start recording'}
        </Button>
      </div>
      <div className="bg-white dark:bg-gray-800 rounded-lg shadow overflow-hidden">
        <table className="w-full text-sm">
          <thead className="bg-gray-50 dark:bg-gray-700 text-gray-600 dark:text-gray-300">
            <tr>
              <th className="text-left px-4 py-2">Camera</th>
              <th className="text-left px-4 py-2">Detector</th>
              <th className="text-left px-4 py-2">FPS</th>
              <th className="text-left px-4 py-2">Latency</th>
              <th className="text-left px-4 py-2">NT4</th>
              <th className="text-left px-4 py-2">Recording</th>
            </tr>
          </thead>
          <tbody>
            {rows.map(({ source, detector, recordSink, stats, status }) => (
              <tr key={source.Id} className="border-t border-gray-100 dark:border-gray-700">
                <td className="px-4 py-3 text-gray-900 dark:text-white font-medium">{source.Name} <span className="text-gray-400 text-xs">#{source.Id}</span></td>
                <td className="px-4 py-3 text-gray-600 dark:text-gray-400">{detector ? `${detector.Sink.Name} (${sinkTypeName(detector.Sink.Type)})` : '—'}</td>
                <td className="px-4 py-3 text-gray-900 dark:text-white">{(stats?.Fps ?? 0).toFixed(1)}</td>
                <td className="px-4 py-3 text-gray-900 dark:text-white">{((stats?.LatencyUs ?? 0) / 1000).toFixed(1)} ms</td>
                <td className="px-4 py-3">
                  {status ? (
                    <span className={`inline-flex items-center gap-1 px-2 py-0.5 rounded text-xs font-medium ${status.Connected ? 'bg-green-100 text-green-800 dark:bg-green-900 dark:text-green-200' : 'bg-red-100 text-red-800 dark:bg-red-900 dark:text-red-200'}`}>
                      {status.Connected ? <Wifi className="w-3 h-3" /> : <WifiOff className="w-3 h-3" />}{status.Connected ? 'Connected' : 'Disconnected'}
                    </span>
                  ) : <span className="text-gray-400 text-xs">not publishing</span>}
                </td>
                <td className="px-4 py-3">
                  {recordSink?.IsRunning ? (
                    <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded text-xs font-medium bg-red-100 text-red-800 dark:bg-red-900 dark:text-red-200">
                      <Circle className="w-2.5 h-2.5 fill-current" />Recording
                    </span>
                  ) : <span className="text-gray-400 text-xs">stopped</span>}
                </td>
              </tr>
            ))}
            {rows.length === 0 && (
              <tr><td colSpan={6} className="px-4 py-8 text-center text-gray-400">No camera sources yet</td></tr>
            )}
          </tbody>
        </table>
      </div>
    </div>
  );
};
