import React from 'react';
import { Field, Select } from './ui';
export interface CameraChoice { id: number; name: string; type: string }

// The one camera picker. `includeSplitHalves` also lists crop sources, which can be one eye of a stereo pair.
export const CameraSelect: React.FC<{
  sources: CameraChoice[]; value: number | ''; onChange: (id: number | '') => void; label: string; hint?: string; includeSplitHalves?: boolean;
}> = ({ sources, value, onChange, label, hint, includeSplitHalves = false }) => {
  const eligible = sources.filter(s => s.type === 'camera' || (includeSplitHalves && s.type === 'crop'));
  return (
    <Field label={label} hint={hint}>
      <Select value={value} onChange={e => onChange(e.target.value ? Number(e.target.value) : '')}>
        <option value="">{includeSplitHalves ? 'Select a camera or a split half…' : 'Select a camera…'}</option>
        {eligible.map(s => <option key={s.id} value={s.id}>{s.name} (#{s.id})</option>)}
      </Select>
    </Field>
  );
};
