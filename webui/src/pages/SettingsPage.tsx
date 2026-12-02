import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { CheckCircle, RotateCcw, Settings as SettingsIcon } from 'lucide-react';
import { api } from '../services/ApiService';
import type { DeviceSettingsData } from '../types';
import { NetworkSection } from '../components/NetworkSection';
import { SettingsSection } from '../components/SettingsSection';
import { PowerSection } from '../components/PowerSection';
import { DataSection } from '../components/DataSection';
import { AboutSection } from '../components/AboutSection';
import { UpdateSection } from '../components/UpdateSection';
import { LogRetentionSection } from '../components/LogRetentionSection';
import { validateSettings } from './settingsValidation';
import type { Problems } from './settingsValidation';
import { Button, ErrorState, Field, Input, Page, PageHeader, Spinner } from '../components/ui';

type Toast = (m: string, t: 'success' | 'error' | 'info') => void;

// The sections, grouped for the side navigation. `id` is the anchor the nav scrolls to.
const GROUPS = [
  { label: 'Robot', items: [{ id: 'networktables', title: 'NetworkTables' }, { id: 'led', title: 'LED ring' }] },
  { label: 'Device', items: [{ id: 'network', title: 'Network' }, { id: 'power', title: 'Power' }] },
  { label: 'Data', items: [{ id: 'logs', title: 'Logs & storage' }, { id: 'backup', title: 'Backup & restore' }] },
  { label: 'System', items: [{ id: 'update', title: 'Update' }, { id: 'about', title: 'About' }] },
] as const;
const SECTION_IDS: string[] = GROUPS.flatMap(g => g.items.map(i => i.id));

const sameSettings = (a: DeviceSettingsData | null, b: DeviceSettingsData | null) => JSON.stringify(a) === JSON.stringify(b);

// Device settings, routed at /settings. Everything here lives on the coprocessor (settings.json), so every browser sees the same values.
// The NetworkTables, LED and log-retention fields are one form saved from the bar at the bottom; the sections below it (network,
// power, backup, update) act immediately with their own buttons.
export const SettingsPage: React.FC<{ onToast: Toast }> = ({ onToast }) => {
  const [saved, setSaved] = useState<DeviceSettingsData | null>(null);
  const [settings, setSettings] = useState<DeviceSettingsData | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [active, setActive] = useState<string>(SECTION_IDS[0]);

  const load = useCallback(() => {
    setLoadError(null);
    api.getDeviceSettings()
      .then(data => { setSaved(data); setSettings(data); })
      .catch(() => setLoadError('Could not load the device settings from the coprocessor.'));
  }, []);
  useEffect(() => { load(); }, [load]);

  const dirty = !sameSettings(saved, settings);
  const problems = useMemo(() => (settings ? validateSettings(settings) : {}), [settings]);
  const invalid = Object.keys(problems).length > 0;
  // problems are shown once the form has been touched, so an untouched first-run page is not covered in errors
  const shown: Problems = dirty ? problems : {};

  // highlight the section nearest the top while scrolling
  useEffect(() => {
    if (!settings) return;
    const observer = new IntersectionObserver(
      entries => {
        const visible = entries.filter(e => e.isIntersecting).sort((a, b) => a.boundingClientRect.top - b.boundingClientRect.top)[0];
        if (visible) setActive(visible.target.id);
      },
      { rootMargin: '-5% 0px -70% 0px' },
    );
    SECTION_IDS.forEach(id => { const el = document.getElementById(id); if (el) observer.observe(el); });
    return () => observer.disconnect();
  }, [settings === null]); // eslint-disable-line react-hooks/exhaustive-deps

  const save = async () => {
    if (!settings || invalid) return;
    setSaving(true);
    try {
      const stored = await api.putDeviceSettings(settings);
      setSaved(stored);
      setSettings(stored);
      onToast('Settings saved', 'success');
    } catch (error) {
      onToast(error instanceof Error && error.message ? error.message : 'Failed to save the settings', 'error');
    } finally {
      setSaving(false);
    }
  };

  const go = (id: string) => {
    setActive(id);
    document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  };

  const nt = settings?.NetworkTables;
  const led = settings?.Led;

  return (
    <Page>
      <PageHeader icon={SettingsIcon} title="Settings" subtitle="Stored on the coprocessor, so every browser sees the same values" />

      {loadError && <ErrorState message={loadError} onRetry={load} />}
      {!loadError && !settings && <Spinner label="Loading the settings" />}

      {settings && nt && led && (
        <div className="grid gap-6 lg:grid-cols-[13rem_minmax(0,1fr)] items-start">
          <nav aria-label="Settings sections" className="lg:sticky lg:top-0 space-y-4">
            {GROUPS.map(group => (
              <div key={group.label}>
                <p className="px-3 mb-1 text-xs font-semibold uppercase tracking-wide text-gray-500 dark:text-gray-400">{group.label}</p>
                <ul className="flex flex-wrap lg:block gap-1">
                  {group.items.map(item => (
                    <li key={item.id}>
                      <button onClick={() => go(item.id)} aria-current={active === item.id ? 'true' : undefined}
                        className={`w-full text-left rounded-lg px-3 py-1.5 text-sm ${active === item.id
                          ? 'bg-blue-50 text-blue-700 dark:bg-blue-950 dark:text-blue-300 font-medium'
                          : 'text-gray-700 dark:text-gray-300 hover:bg-gray-100 dark:hover:bg-gray-800'}`}>
                        {item.title}
                      </button>
                    </li>
                  ))}
                </ul>
              </div>
            ))}
          </nav>

          <div className="space-y-10 min-w-0">
            <div className="space-y-4">
              <h2 className="text-sm font-semibold uppercase tracking-wide text-gray-500 dark:text-gray-400">Robot</h2>
              <div className="grid gap-6 xl:grid-cols-2 items-start">
                <div id="networktables" className="scroll-mt-4">
                  <SettingsSection title="NetworkTables connection"
                    hint={'Used by every node\'s "Publish to NT4" toggle - a robot has one NT4 server. Changing it reconnects the nodes already publishing.'}>
                    <fieldset className="flex gap-4 text-sm text-gray-700 dark:text-gray-300">
                      <legend className="sr-only">How to find the robot</legend>
                      <label className="flex items-center gap-1.5">
                        <input type="radio" name="nt-mode" checked={nt.Mode === 'team'} onChange={() => setSettings({ ...settings, NetworkTables: { ...nt, Mode: 'team' } })} />Team number
                      </label>
                      <label className="flex items-center gap-1.5">
                        <input type="radio" name="nt-mode" checked={nt.Mode === 'server'} onChange={() => setSettings({ ...settings, NetworkTables: { ...nt, Mode: 'server' } })} />Server address
                      </label>
                    </fieldset>
                    {nt.Mode === 'team' ? (
                      <Field label="Team number" error={shown.teamNumber} hint="The robot is found at roboRIO-<team>-FRC.local or 10.TE.AM.2.">
                        <Input type="number" inputMode="numeric" value={nt.TeamNumber ?? ''} placeholder="e.g. 1234"
                          onChange={e => setSettings({ ...settings, NetworkTables: { ...nt, TeamNumber: e.target.value === '' ? null : parseInt(e.target.value) } })} />
                      </Field>
                    ) : (
                      <div className="grid grid-cols-[1fr_8rem] gap-3">
                        <Field label="Server address" error={shown.serverAddress}>
                          <Input type="text" value={nt.ServerAddress ?? ''} placeholder="e.g. 10.0.0.2"
                            onChange={e => setSettings({ ...settings, NetworkTables: { ...nt, ServerAddress: e.target.value } })} />
                        </Field>
                        <Field label="Port" error={shown.port} hint="Empty = default">
                          <Input type="number" inputMode="numeric" value={nt.Port || ''} placeholder="5810"
                            onChange={e => setSettings({ ...settings, NetworkTables: { ...nt, Port: e.target.value === '' ? 0 : parseInt(e.target.value) } })} />
                        </Field>
                      </div>
                    )}
                    <div className="grid grid-cols-2 gap-3">
                      <Field label="Root table" error={shown.rootTable}>
                        <Input type="text" value={nt.RootTable} onChange={e => setSettings({ ...settings, NetworkTables: { ...nt, RootTable: e.target.value } })} />
                      </Field>
                      <Field label="Client identity">
                        <Input type="text" value={nt.ClientIdentity} onChange={e => setSettings({ ...settings, NetworkTables: { ...nt, ClientIdentity: e.target.value } })} />
                      </Field>
                    </div>
                  </SettingsSection>
                </div>

                <div id="led" className="scroll-mt-4">
                  <SettingsSection title="LED ring" hint="The GPIO line that lights the camera's LED ring, driven by the robot's LED commands. Leave off if there is none.">
                    <label className="flex items-center gap-2 text-sm text-gray-700 dark:text-gray-300">
                      <input type="checkbox" checked={led.Enabled} onChange={e => setSettings({ ...settings, Led: { ...led, Enabled: e.target.checked } })} />
                      Drive an LED from a GPIO line
                    </label>
                    {led.Enabled && (
                      <div className="grid grid-cols-3 gap-3 items-end">
                        <Field label="GPIO chip">
                          <Input type="number" min={0} value={led.Chip} onChange={e => setSettings({ ...settings, Led: { ...led, Chip: parseInt(e.target.value) || 0 } })} />
                        </Field>
                        <Field label="Line">
                          <Input type="number" min={0} value={led.Line} onChange={e => setSettings({ ...settings, Led: { ...led, Line: parseInt(e.target.value) || 0 } })} />
                        </Field>
                        <label className="flex items-center gap-2 text-sm text-gray-700 dark:text-gray-300 pb-2">
                          <input type="checkbox" checked={led.ActiveLow} onChange={e => setSettings({ ...settings, Led: { ...led, ActiveLow: e.target.checked } })} />Active low
                        </label>
                      </div>
                    )}
                  </SettingsSection>
                </div>
              </div>
            </div>

            <div className="space-y-4">
              <h2 className="text-sm font-semibold uppercase tracking-wide text-gray-500 dark:text-gray-400">Device</h2>
              <p className="text-xs text-gray-500 dark:text-gray-400 -mt-2">These act as soon as you press their own buttons; they are not part of the form saved below.</p>
              <div className="grid gap-6 xl:grid-cols-2 items-start">
                <div id="network" className="scroll-mt-4"><NetworkSection onToast={onToast} /></div>
                <div id="power" className="scroll-mt-4"><PowerSection onToast={onToast} /></div>
              </div>
            </div>

            <div className="space-y-4">
              <h2 className="text-sm font-semibold uppercase tracking-wide text-gray-500 dark:text-gray-400">Data</h2>
              <div className="grid gap-6 xl:grid-cols-2 items-start">
                <div id="logs" className="scroll-mt-4">
                  <LogRetentionSection logs={settings.Logs} onChange={logs => setSettings({ ...settings, Logs: logs })} onToast={onToast} />
                </div>
                <div id="backup" className="scroll-mt-4"><DataSection onToast={onToast} /></div>
              </div>
            </div>

            <div className="space-y-4">
              <h2 className="text-sm font-semibold uppercase tracking-wide text-gray-500 dark:text-gray-400">System</h2>
              <div className="grid gap-6 xl:grid-cols-2 items-start">
                <div id="update" className="scroll-mt-4"><UpdateSection onToast={onToast} /></div>
                <div id="about" className="scroll-mt-4"><AboutSection /></div>
              </div>
            </div>
          </div>
        </div>
      )}

      {settings && (
        <div className="sticky bottom-0 -mx-6 -mb-6 px-6 py-3 bg-white/95 dark:bg-gray-900/95 backdrop-blur border-t border-gray-200 dark:border-gray-700 flex items-center justify-end gap-3">
          <span role="status" className={`mr-auto text-sm ${dirty ? (invalid ? 'text-red-600 dark:text-red-400' : 'text-amber-600 dark:text-amber-400') : 'text-gray-500 dark:text-gray-400'}`}>
            {dirty ? (invalid ? 'Fix the highlighted fields to save.' : 'You have unsaved changes (NetworkTables, LED, logs).') : 'All changes saved.'}
          </span>
          <Button onClick={() => setSettings(saved)} disabled={!dirty || saving}><RotateCcw className="w-4 h-4" aria-hidden="true" />Revert</Button>
          <Button variant="primary" onClick={save} disabled={!dirty || invalid || saving}><CheckCircle className="w-4 h-4" aria-hidden="true" />{saving ? 'Saving...' : 'Save'}</Button>
        </div>
      )}
    </Page>
  );
};
