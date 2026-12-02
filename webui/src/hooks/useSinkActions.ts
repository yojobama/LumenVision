import { useCallback } from 'react';
import { api } from '../services/ApiService';
import { useSnapshot } from './StateContext';
import { useToast } from '../contexts/ToastContext';
import { sinkTypeName } from '../graph/model';

export interface NodeRef { id: number; name: string }

// The preview, recording and NetworkTables toggles for a node (a camera or a detector). Each one drives a companion sink bound to the node:
// it is created on first use, then switched on and off. State is read from the snapshot, never kept locally.
export function useSinkActions() {
  const { snapshot } = useSnapshot();
  const toast = useToast();

  const companion = useCallback((kind: string, nodeId: number) =>
    snapshot?.Sinks.find(s => sinkTypeName(s.Sink.Type) === kind && s.Sink.Source?.Id === nodeId), [snapshot]);

  const toggleCompanion = useCallback(async (
    kind: string, node: NodeRef, create: (name: string) => Promise<number>, suffix: string, failure: string,
  ) => {
    try {
      const existing = companion(kind, node.id);
      if (existing) {
        await api.toggleSink(existing.Sink.Id, !existing.IsRunning);
        return;
      }
      const id = await create(`${node.name}-${suffix}`);
      await api.bindSinkToSource(id, node.id);
      await api.toggleSink(id, true);
    } catch (error) {
      toast(error instanceof Error && error.message ? error.message : failure, 'error');
    }
  }, [companion, toast]);

  return {
    togglePreview: (node: NodeRef) => toggleCompanion('WebRTCSink', node, name => api.createWebRTCSink(name), 'preview', 'Failed to toggle the preview'),
    toggleRecording: (node: NodeRef) => toggleCompanion('RecordSink', node, name => api.createRecordSink(name), 'recording', 'Failed to toggle recording'),
    toggleNt4: (node: NodeRef) => toggleCompanion('NetworkTablesSink', node, name => api.createNetworkTablesSinkFromSettings(name), 'nt4', 'Failed to toggle NT4 publish'),
    setEnabled: async (sinkId: number, enabled: boolean) => {
      try { await api.toggleSink(sinkId, enabled); } catch { toast('Failed to toggle the sink', 'error'); }
    },
  };
}
