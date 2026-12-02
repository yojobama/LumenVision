import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, Download, Pause, Play, Trash2, X } from 'lucide-react';
import { api } from '../services/ApiService';
import { useSnapshot } from '../hooks/StateContext';
import type { LogEntry } from '../types';
import { Button } from './ui';

const LEVELS = ['debug', 'info', 'warning', 'error'] as const;
const LEVEL_STYLE = ['text-gray-400', 'text-gray-700 dark:text-gray-300', 'text-amber-600 dark:text-amber-400', 'text-red-600 dark:text-red-400'];
const MAX_ENTRIES = 2000;
const HEIGHT_KEY = 'logPanelHeight';
const MIN_HEIGHT = 140;

export type LogPanelTab = 'logs' | 'alerts';

function loadHeight(): number {
  try {
    const saved = Number(localStorage.getItem(HEIGHT_KEY));
    if (saved >= MIN_HEIGHT) return saved;
  } catch { /* storage unavailable */ }
  return 280;
}

// The one place for the device's logs and the server's alerts. It is docked under the page (the page above shrinks to make room, so
// nothing is covered), toggled with the backtick key or the header button, and resized by dragging its top edge.
export const LogPanel: React.FC<{ tab: LogPanelTab; onTabChange: (tab: LogPanelTab) => void; onClose: () => void }> = ({ tab, onTabChange, onClose }) => {
  const { snapshot } = useSnapshot();
  const alerts = snapshot?.Alerts ?? [];

  const [height, setHeight] = useState(loadHeight);
  const [entries, setEntries] = useState<LogEntry[]>([]);
  const [level, setLevel] = useState<(typeof LEVELS)[number]>('info');
  const [filter, setFilter] = useState('');
  const [paused, setPaused] = useState(false);
  const pausedRef = useRef(false);
  const scroller = useRef<HTMLDivElement>(null);
  useEffect(() => { pausedRef.current = paused; }, [paused]);

  // history first, then the live feed; both restart when the level changes
  useEffect(() => {
    let cancelled = false;
    let socket: WebSocket | undefined;
    let reconnect: ReturnType<typeof setTimeout> | undefined;

    const follow = () => {
      if (cancelled) return;
      const protocol = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
      socket = new WebSocket(`${protocol}//${window.location.host}/ws/logs?level=${level}`);
      socket.onmessage = event => {
        if (pausedRef.current) return;
        try {
          const entry: LogEntry = JSON.parse(event.data);
          setEntries(current => [...current.slice(-(MAX_ENTRIES - 1)), entry]);
        } catch { /* a malformed message is skipped */ }
      };
      socket.onclose = () => { if (!cancelled) reconnect = setTimeout(follow, 2000); };
      socket.onerror = () => socket?.close();
    };

    api.getLogEntries(300, level)
      .then(history => { if (!cancelled) setEntries(history); })
      .catch(() => { if (!cancelled) setEntries([]); })
      .finally(follow);

    return () => {
      cancelled = true;
      clearTimeout(reconnect);
      socket?.close();
    };
  }, [level]);

  const shown = useMemo(() => {
    const text = filter.trim().toLowerCase();
    return text ? entries.filter(e => e.Message.toLowerCase().includes(text) || e.Source.includes(text)) : entries;
  }, [entries, filter]);

  // stick to the bottom while following
  useEffect(() => {
    if (tab === 'logs' && !paused && scroller.current) scroller.current.scrollTop = scroller.current.scrollHeight;
  }, [shown, paused, tab]);

  const startResize = useCallback((event: React.PointerEvent) => {
    event.preventDefault();
    const startY = event.clientY;
    const startHeight = height;
    let latest = startHeight;
    const move = (e: PointerEvent) => {
      latest = Math.min(Math.max(startHeight + (startY - e.clientY), MIN_HEIGHT), Math.round(window.innerHeight * 0.8));
      setHeight(latest);
    };
    const up = () => {
      window.removeEventListener('pointermove', move);
      window.removeEventListener('pointerup', up);
      try { localStorage.setItem(HEIGHT_KEY, String(latest)); } catch { /* storage unavailable */ }
    };
    window.addEventListener('pointermove', move);
    window.addEventListener('pointerup', up);
  }, [height]);

  const tabClass = (active: boolean) =>
    `px-3 py-1 rounded text-sm font-medium ${active ? 'bg-blue-600 text-white' : 'text-gray-600 dark:text-gray-300 hover:bg-gray-100 dark:hover:bg-gray-700'}`;

  return (
    <section aria-label="Logs and alerts" style={{ height }} className="shrink-0 flex flex-col bg-white dark:bg-gray-900 border-t border-gray-300 dark:border-gray-600">
      <div
        role="separator"
        aria-orientation="horizontal"
        aria-label="Resize the log panel"
        onPointerDown={startResize}
        className="h-1.5 -mt-0.5 cursor-row-resize bg-transparent hover:bg-blue-500/40 shrink-0"
      />
      <div className="flex items-center gap-2 px-3 py-1.5 border-b border-gray-200 dark:border-gray-700 text-sm shrink-0">
        <div role="tablist" className="flex gap-1">
          <button role="tab" aria-selected={tab === 'logs'} onClick={() => onTabChange('logs')} className={tabClass(tab === 'logs')}>Logs</button>
          <button role="tab" aria-selected={tab === 'alerts'} onClick={() => onTabChange('alerts')} className={tabClass(tab === 'alerts')}>
            Alerts{alerts.length > 0 && <span className="ml-1.5 rounded-full bg-amber-500 px-1.5 text-xs text-white">{alerts.length}</span>}
          </button>
        </div>
        {tab === 'logs' && (
          <>
            <select value={level} onChange={e => setLevel(e.target.value as (typeof LEVELS)[number])} aria-label="Minimum level"
              className="px-2 py-1 border border-gray-300 dark:border-gray-600 rounded dark:bg-gray-800 dark:text-white">
              {LEVELS.map(l => <option key={l} value={l}>{l === 'debug' ? 'everything' : `${l} and up`}</option>)}
            </select>
            <input value={filter} onChange={e => setFilter(e.target.value)} placeholder="Filter text..." aria-label="Filter log text"
              className="flex-1 max-w-xs px-2 py-1 border border-gray-300 dark:border-gray-600 rounded dark:bg-gray-800 dark:text-white" />
            <Button size="sm" onClick={() => setPaused(p => !p)} aria-label={paused ? 'Resume the live feed' : 'Pause the live feed'} title={paused ? 'Resume' : 'Pause'}>
              {paused ? <Play className="w-4 h-4" aria-hidden="true" /> : <Pause className="w-4 h-4" aria-hidden="true" />}
            </Button>
            <Button size="sm" onClick={() => setEntries([])} aria-label="Clear this view" title="Clear this view (the log files are kept)"><Trash2 className="w-4 h-4" aria-hidden="true" /></Button>
            <a href={api.getLogDownloadUrl()} download aria-label="Download every log file" title="Download every log file"
              className="inline-flex items-center rounded-lg bg-gray-100 dark:bg-gray-700 px-2.5 py-1 text-gray-900 dark:text-gray-100 hover:bg-gray-200 dark:hover:bg-gray-600">
              <Download className="w-4 h-4" aria-hidden="true" />
            </a>
          </>
        )}
        <span className="flex-1" />
        {tab === 'logs' && <span className="text-xs text-gray-500 dark:text-gray-400">{shown.length} lines</span>}
        <Button size="sm" variant="ghost" onClick={onClose} aria-label="Close the log panel" title="Close (`)"><X className="w-4 h-4" aria-hidden="true" /></Button>
      </div>

      {tab === 'logs' ? (
        <div ref={scroller} className="flex-1 min-h-0 overflow-y-auto font-mono text-xs px-3 py-2 space-y-0.5">
          {shown.length === 0 && <div className="text-gray-400">Nothing logged at this level yet.</div>}
          {shown.map(entry => (
            <div key={entry.Id} className={`whitespace-pre-wrap break-words ${LEVEL_STYLE[entry.Level] ?? ''}`}>
              <span className="text-gray-400">{new Date(entry.TimeUtc).toLocaleTimeString()}</span> <span className="text-gray-400">[{entry.Source}]</span> {entry.Message}
            </div>
          ))}
        </div>
      ) : (
        <div className="flex-1 min-h-0 overflow-y-auto px-3 py-2 space-y-2">
          {alerts.length === 0 && <p className="text-sm text-gray-500 dark:text-gray-400">No active alerts.</p>}
          {alerts.map(message => (
            <div key={message} role="alert" className="flex items-start gap-2 rounded border-l-4 border-amber-500 bg-amber-50 dark:bg-amber-950 p-3 text-sm text-amber-900 dark:text-amber-100">
              <AlertTriangle className="w-4 h-4 mt-0.5 shrink-0 text-amber-600" aria-hidden="true" />
              <span>{message}</span>
            </div>
          ))}
        </div>
      )}
    </section>
  );
};
