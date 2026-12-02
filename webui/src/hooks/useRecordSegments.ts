import { useCallback, useEffect, useState } from 'react';
import { api } from '../services/ApiService';
import { useToast } from '../contexts/ToastContext';
import type { RecordSegment } from '../types';

// A RecordSink's saved segments, re-read when it starts or stops (a segment is finalised on stop), with promote and delete.
export function useRecordSegments(sinkId: number | null, running: boolean) {
  const toast = useToast();
  const [segments, setSegments] = useState<RecordSegment[]>([]);
  const [promoting, setPromoting] = useState<string | null>(null);

  const refresh = useCallback(async () => {
    if (sinkId === null) { setSegments([]); return; }
    try {
      setSegments(await api.getRecordSinkSegments(sinkId));
    } catch {
      toast('Failed to load the recorded segments', 'error');
    }
  }, [sinkId, toast]);

  useEffect(() => { refresh(); }, [refresh, running]);

  const promote = async (fileName: string) => {
    if (sinkId === null) return;
    setPromoting(fileName);
    try {
      await api.promoteRecordSinkSegment(sinkId, fileName);
      toast(`"${fileName}" is now available as a Video File source`, 'success');
    } catch {
      toast(`Failed to use "${fileName}" as a source`, 'error');
    } finally {
      setPromoting(null);
    }
  };

  const remove = async (fileName: string) => {
    if (sinkId === null) return;
    try {
      await api.deleteRecordSinkSegment(sinkId, fileName);
      await refresh();
    } catch {
      toast(`Failed to delete "${fileName}"`, 'error');
    }
  };

  return { segments, refresh, promoting, promote, remove };
}
