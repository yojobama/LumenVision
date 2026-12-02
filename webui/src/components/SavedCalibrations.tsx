import React, { useEffect, useState } from 'react';
import { CheckCircle, XCircle } from 'lucide-react';
import { api } from '../services/ApiService';
import { Card } from './ui';
import type { StoredCameraCalibration, StoredStereoCalibration } from '../types';
import { EPIPOLAR_RMS_GATE } from '../types';

// Every saved camera and stereo calibration.
export const SavedCalibrations: React.FC = () => {
  const [camera, setCamera] = useState<StoredCameraCalibration[] | null>(null);
  const [stereo, setStereo] = useState<StoredStereoCalibration[] | null>(null);

  useEffect(() => {
    api.getSavedCalibrations().then(setCamera).catch(() => setCamera([]));
    api.getSavedStereoCalibrations().then(setStereo).catch(() => setStereo([]));
  }, []);

  const date = (ms: number) => new Date(ms).toLocaleDateString();

  return (
    <Card title="Saved calibrations">
      <h3 className="text-sm font-medium text-gray-700 dark:text-gray-300 mb-2">Cameras</h3>
      {camera === null && <p className="text-sm text-gray-500 dark:text-gray-400">Loading…</p>}
      {camera?.length === 0 && <p className="text-sm text-gray-500 dark:text-gray-400">No saved camera calibrations yet</p>}
      <ul className="space-y-1 mb-4">
        {camera?.map((c, i) => (
          <li key={`${c.CameraPath}-${c.CalibratedAtUnixMs}-${i}`} className="text-sm text-gray-700 dark:text-gray-300">
            <span className="font-mono text-xs">{c.CameraPath}</span> · {c.Result.ImageWidth}×{c.Result.ImageHeight} · rms {c.Result.Rms.toFixed(3)} · {date(c.CalibratedAtUnixMs)}
          </li>
        ))}
      </ul>
      <h3 className="text-sm font-medium text-gray-700 dark:text-gray-300 mb-2">Stereo pairs</h3>
      {stereo === null && <p className="text-sm text-gray-500 dark:text-gray-400">Loading…</p>}
      {stereo?.length === 0 && <p className="text-sm text-gray-500 dark:text-gray-400">No saved stereo calibrations yet</p>}
      <ul className="space-y-1">
        {stereo?.map((c, i) => (
          <li key={`${c.LeftCameraPath}-${c.RightCameraPath}-${c.CalibratedAtUnixMs}-${i}`} className="text-sm text-gray-700 dark:text-gray-300 flex items-center gap-2">
            {c.Result.EpipolarRms < EPIPOLAR_RMS_GATE ? <CheckCircle className="w-3 h-3 text-green-500" /> : <XCircle className="w-3 h-3 text-red-500" />}
            <span>
              <span className="font-mono text-xs">{c.LeftCameraPath}{c.RightCameraPath !== c.LeftCameraPath ? ` + ${c.RightCameraPath}` : ' (split)'}</span> ·
              {' '}{c.Result.ImageWidth}×{c.Result.ImageHeight} · epipolar {c.Result.EpipolarRms.toFixed(3)}px · baseline {c.Result.BaselineMeters.toFixed(3)}m · {date(c.CalibratedAtUnixMs)}
            </span>
          </li>
        ))}
      </ul>
    </Card>
  );
};
