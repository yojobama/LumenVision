import { useCallback, useEffect, useState } from 'react';
import { api } from '../services/ApiService';
import { usePolling } from './usePolling';
import type { CalibrationStatus } from '../types';

// The saved calibration's state for one camera, and whether it is for another resolution than the camera runs at now.
// With pollMs it re-checks on that interval, paused while the tab is hidden; refresh() re-checks on demand.
export function useCalibrationStatus(sourceId: number | null | '', pollMs?: number) {
  const [status, setStatus] = useState<CalibrationStatus | null>(null);

  const refresh = useCallback(() => {
    if (sourceId === null || sourceId === '') return Promise.resolve();
    return api.getCalibrationStatus(sourceId).then(setStatus).catch(() => { /* keep the last known state */ });
  }, [sourceId]);

  useEffect(() => {
    setStatus(null);
    if (sourceId === null || sourceId === '') return;
    refresh();
  }, [sourceId, refresh]);
  usePolling(refresh, pollMs ?? 1000, !!pollMs);

  const stale = !!status && status.HasCalibration && !status.MatchesCurrentResolution;
  return { status, stale, refresh };
}
