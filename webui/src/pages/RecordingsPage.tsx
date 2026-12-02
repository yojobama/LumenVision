import React from 'react';
import { RefreshCw } from 'lucide-react';
import { useSnapshot } from '../hooks/StateContext';
import { useRecordSegments } from '../hooks/useRecordSegments';
import { sinkTypeName } from '../graph/model';
import { Button, Card, EmptyState, Spinner } from '../components/ui';
import { RecordingSegmentRow } from '../components/RecordingSegmentRow';
import type { WsSinkState } from '../types';

const RecordSinkCard: React.FC<{ sink: WsSinkState }> = ({ sink }) => {
  const { segments, refresh, promoting, promote, remove } = useRecordSegments(sink.Sink.Id, sink.IsRunning);
  return (
    <Card
      title={sink.Sink.Name}
      actions={
        <>
          <span className={`text-xs px-2 py-0.5 rounded ${sink.IsRunning ? 'bg-red-100 text-red-800 dark:bg-red-900 dark:text-red-200' : 'bg-gray-100 text-gray-500 dark:bg-gray-700 dark:text-gray-400'}`}>
            {sink.IsRunning ? 'Recording' : 'Stopped'}
          </span>
          <Button size="sm" onClick={refresh} aria-label={`Refresh ${sink.Sink.Name}`}><RefreshCw className="w-3.5 h-3.5" aria-hidden="true" /></Button>
        </>
      }
    >
      {segments.length === 0 ? (
        <p className="text-xs text-gray-400">No segments yet.</p>
      ) : (
        <div className="space-y-1">
          {segments.map(seg => (
            <RecordingSegmentRow key={seg.FileName} sinkId={sink.Sink.Id} segment={seg} promoting={promoting === seg.FileName}
              onPromote={() => promote(seg.FileName)} onDelete={() => remove(seg.FileName)} />
          ))}
        </div>
      )}
    </Card>
  );
};

// Every RecordSink's segments in one place.
export const RecordingsPage: React.FC = () => {
  const { snapshot, connected } = useSnapshot();
  if (!snapshot) return <Spinner label={connected ? 'Waiting for the first state snapshot' : 'Connecting to the coprocessor'} />;
  const recordSinks = snapshot.Sinks.filter(s => sinkTypeName(s.Sink.Type) === 'RecordSink');
  if (recordSinks.length === 0) {
    return <EmptyState title="No recordings yet" hint="Start one from a camera or detector's Inspector panel in the Graph, or use the Dashboard's Start recording button." />;
  }
  return <div className="space-y-4">{recordSinks.map(s => <RecordSinkCard key={s.Sink.Id} sink={s} />)}</div>;
};
