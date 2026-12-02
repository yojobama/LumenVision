import React from 'react';
import { Camera, Target, Activity, MonitorSpeaker, StopCircle, PlayCircle, ExternalLink } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import { useSnapshot } from '../hooks/StateContext';
import { useSinkActions } from '../hooks/useSinkActions';
import { useToast } from '../contexts/ToastContext';
import { sinkTypeName, sourceTypeName } from '../graph/model';
import { StreamView } from '../components/StreamView';
import { SystemStatsCards } from '../components/SystemStatsCards';
import { CamerasTable } from '../components/CamerasTable';
import { ToggleSwitch } from '../components/ToggleSwitch';
import { Button, Card, EmptyState, Page, Spinner } from '../components/ui';

// Sinks the UI creates for you (preview, NT4 publish) are not listed; they are controlled from the node they belong to.
const HIDDEN_SINKS = new Set(['WebRTCSink', 'NetworkTablesSink']);
const SOURCE_LABEL: Record<string, string> = { Camera: 'camera', ImageFile: 'image file', VideoFile: 'video file', SinkOutput: 'sink output', Crop: 'crop' };

const OpenInGraph: React.FC = () => {
  const navigate = useNavigate();
  return (
    <Button size="sm" variant="ghost" onClick={() => navigate('/graph')} className="text-blue-600 dark:text-blue-400">
      Open in graph <ExternalLink className="w-3 h-3" aria-hidden="true" />
    </Button>
  );
};

export const DashboardPage: React.FC = () => {
  const { snapshot, connected } = useSnapshot();
  const toast = useToast();
  const actions = useSinkActions();
  const navigate = useNavigate();
  if (!snapshot) return <Spinner label={connected ? 'Waiting for the first state snapshot' : 'Connecting to the coprocessor'} />;

  const visibleSinks = snapshot.Sinks.filter(s => !HIDDEN_SINKS.has(sinkTypeName(s.Sink.Type)));
  const previews = snapshot.Sinks.filter(s => sinkTypeName(s.Sink.Type) === 'WebRTCSink');
  const live = previews.filter(s => s.IsRunning);

  return (
    <Page>
      <SystemStatsCards />
      <CamerasTable />

      <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
        <Card title="Sources" actions={<OpenInGraph />}>
          {snapshot.Sources.length === 0 ? (
            <EmptyState icon={Camera} title="No sources yet" action={<Button variant="primary" onClick={() => navigate('/graph')}>Add one in the graph</Button>} />
          ) : (
            <div className="space-y-3 max-h-64 overflow-y-auto">
              {snapshot.Sources.map(source => (
                <div key={source.Id} className="flex items-center justify-between p-3 bg-gray-50 dark:bg-gray-700 rounded-lg">
                  <div>
                    <p className="font-medium text-gray-900 dark:text-white">{source.Name || `Source ${source.Id}`}</p>
                    <p className="text-xs text-gray-500 dark:text-gray-400">{SOURCE_LABEL[sourceTypeName(source.Type)] ?? 'source'}</p>
                  </div>
                  <span className="text-xs text-gray-400">#{source.Id}</span>
                </div>
              ))}
            </div>
          )}
        </Card>

        <Card title="Processing sinks" actions={<OpenInGraph />}>
          {visibleSinks.length === 0 ? (
            <EmptyState icon={Target} title="No sinks yet" action={<Button variant="primary" onClick={() => navigate('/graph')}>Add one in the graph</Button>} />
          ) : (
            <div className="space-y-3 max-h-64 overflow-y-auto">
              {visibleSinks.map(({ Sink: sink, IsRunning }) => {
                const preview = previews.find(p => p.Sink.Source?.Id === sink.Id);
                const previewing = preview?.IsRunning ?? false;
                return (
                  <div key={sink.Id} className="flex items-center justify-between p-3 bg-gray-50 dark:bg-gray-700 rounded-lg">
                    <div>
                      <p className="font-medium text-gray-900 dark:text-white">{sink.Name || `Sink ${sink.Id}`}</p>
                      <p className="text-xs text-gray-500 dark:text-gray-400">{sinkTypeName(sink.Type)}</p>
                    </div>
                    <div className="flex items-center gap-2">
                      <ToggleSwitch enabled={IsRunning} onChange={enabled => actions.setEnabled(sink.Id, enabled)} />
                      {previewing && <span className="px-2 py-1 bg-red-100 text-red-800 dark:bg-red-900 dark:text-red-200 rounded text-xs font-medium">LIVE</span>}
                      <button onClick={() => actions.togglePreview({ id: sink.Id, name: sink.Name })}
                        className={`p-1 ${previewing ? 'text-red-600 hover:text-red-700' : 'text-green-600 hover:text-green-700'}`}
                        aria-label={previewing ? `Stop the preview of ${sink.Name}` : `Start a preview of ${sink.Name}`}
                        title={previewing ? 'Stop preview' : 'Start preview'}>
                        {previewing ? <StopCircle className="w-4 h-4" aria-hidden="true" /> : <PlayCircle className="w-4 h-4" aria-hidden="true" />}
                      </button>
                    </div>
                  </div>
                );
              })}
            </div>
          )}
        </Card>
      </div>

      {live.length > 0 ? (
        <section className="space-y-4" aria-label="Live streams">
          <div className="flex items-center justify-between">
            <h2 className="text-xl font-bold text-gray-900 dark:text-white flex items-center gap-2"><Activity className="w-5 h-5" aria-hidden="true" />Live streams</h2>
            <Button variant="danger" size="sm" onClick={() => live.forEach(s => actions.setEnabled(s.Sink.Id, false))} className="gap-1">
              <StopCircle className="w-4 h-4" aria-hidden="true" />Stop all streams
            </Button>
          </div>
          <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
            {live.map(s => (
              <StreamView
                key={s.Sink.Id}
                sinkId={s.Sink.Id}
                sourceId={s.Sink.Source?.Id ?? null}
                onStop={() => actions.setEnabled(s.Sink.Id, false)}
                onError={error => { actions.setEnabled(s.Sink.Id, false); toast(`Stream error for ${s.Sink.Name}: ${error}`, 'error'); }}
              />
            ))}
          </div>
        </section>
      ) : (
        <EmptyState icon={MonitorSpeaker} title="No active streams" hint="Start a live preview from a node in the Graph, or with the play button on a sink above."
          action={<Button variant="primary" onClick={() => navigate('/graph')}><Target className="w-4 h-4" aria-hidden="true" />Go to the graph</Button>} />
      )}
    </Page>
  );
};
