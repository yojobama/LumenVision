import React, { useCallback, useEffect, useState } from 'react';
import { api } from '../services/ApiService';
import { SettingsSection } from './SettingsSection';
import { Button, Field, Input, useConfirm } from './ui';
import type { DeviceLogSettings, LogUsage } from '../types';

const megabytes = (bytes: number) => `${(bytes / (1024 * 1024)).toFixed(bytes < 10 * 1024 * 1024 ? 1 : 0)} MB`;

// How much log history to keep (the numbers are saved with the rest of the settings), how much disk the logs use now, and a way to erase them.
export const LogRetentionSection: React.FC<{
  logs: DeviceLogSettings;
  onChange: (logs: DeviceLogSettings) => void;
  onToast: (m: string, t: 'success' | 'error' | 'info') => void;
}> = ({ logs, onChange, onToast }) => {
  const [usage, setUsage] = useState<LogUsage | null>(null);
  const confirm = useConfirm();

  const refresh = useCallback(() => {
    api.getLogUsage().then(setUsage).catch(() => setUsage(null));
  }, []);

  useEffect(() => {
    refresh();
  }, [refresh]);

  const clear = async () => {
    const ok = await confirm({ title: 'Erase every log?', message: 'Rotated copies are deleted and the current files are emptied. This cannot be undone.', confirmLabel: 'Erase logs', danger: true });
    if (!ok) return;
    try {
      const count = await api.clearLogs();
      onToast(`Cleared ${count} log files`, 'success');
      refresh();
    } catch {
      onToast('Failed to clear the logs', 'error');
    }
  };

  const number = (label: string, key: keyof DeviceLogSettings, min: number, max: number, hint: string) => (
    <Field label={label} hint={hint}>
      <Input type="number" min={min} max={max} value={logs[key]}
        onChange={e => onChange({ ...logs, [key]: Math.min(max, Math.max(min, parseInt(e.target.value) || min)) })} />
    </Field>
  );

  return (
    <SettingsSection title="Logs & storage" hint="Every log call is kept; what is limited is how much history stays on disk. The retention numbers are saved with the form at the bottom of the page; the live log viewer is the Logs button in the header.">
      <div className="grid grid-cols-2 gap-3">
        {number('File size (MB)', 'MaxFileMb', 1, 1024, 'A log file is rotated once it reaches this size.')}
        {number('Rotated copies kept', 'FilesKept', 0, 20, 'How many older copies of LumenCore\'s and the store\'s logs are kept next to the live file.')}
        {number('Server log budget (MB)', 'ServerBudgetMb', 1, 10240, 'Everything under logs/ together; the oldest files go first.')}
        {number('Keep server logs (days)', 'KeepDays', 1, 365, 'Server log files older than this are deleted.')}
      </div>
      <div className="flex items-center justify-between text-sm text-gray-700 dark:text-gray-300">
        <span>
          {usage ? `${megabytes(usage.TotalBytes)} in ${usage.Files} files (LumenCore ${megabytes(usage.CoreBytes)}, server ${megabytes(usage.ServerBytes)}, store ${megabytes(usage.DatabaseBytes)})` : 'Reading disk use...'}
        </span>
        <span className="flex gap-2">
          <Button size="sm" onClick={refresh}>Refresh</Button>
          <Button size="sm" variant="danger" onClick={clear}>Clear logs</Button>
        </span>
      </div>
    </SettingsSection>
  );
};
