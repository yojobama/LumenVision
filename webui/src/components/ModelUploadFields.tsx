import React from 'react';
import { Field, Input, Select } from './ui';
import { ThresholdFields } from './ThresholdFields';
import { MODEL_VARIANTS } from './modelDraft';
import type { ModelDraft } from './modelDraft';

// The one set of fields for describing a model to upload; the caller owns the draft and the upload button.
export const ModelUploadFields: React.FC<{ draft: ModelDraft; onChange: (draft: ModelDraft) => void }> = ({ draft, onChange }) => {
  const set = (patch: Partial<ModelDraft>) => onChange({ ...draft, ...patch });
  return (
    <div className="space-y-3">
      <Field label="Model name"><Input value={draft.name} onChange={e => set({ name: e.target.value })} placeholder="Model name" required /></Field>
      <Field label="Network family">
        <Select value={draft.variant} onChange={e => set({ variant: parseInt(e.target.value) })}>
          {MODEL_VARIANTS.map((label, value) => <option key={label} value={value}>{label}</option>)}
        </Select>
      </Field>
      <Field label="Input size (px)" hint="What the network was exported with; it cannot be changed afterwards.">
        <Input type="number" min={32} step={32} value={draft.inputSize} onChange={e => set({ inputSize: parseInt(e.target.value) || 640 })} />
      </Field>
      <ThresholdFields confThreshold={draft.confThreshold} nmsThreshold={draft.nmsThreshold} onChange={t => set(t)} />
      <Field label="Weights (.onnx or .rknn)" hint="The backend (ONNX Runtime or RKNN/NPU) follows the file extension. A .rknn export is produced offline with rknn-toolkit2 on an x86 host.">
        <input type="file" accept=".onnx,.rknn" onChange={e => set({ modelFile: e.target.files?.[0] ?? null })} className="block w-full text-sm text-gray-700 dark:text-gray-300" />
      </Field>
      <Field label="Class labels (optional, one per line)">
        <input type="file" accept=".txt" onChange={e => set({ labelsFile: e.target.files?.[0] ?? null })} className="block w-full text-sm text-gray-700 dark:text-gray-300" />
      </Field>
    </div>
  );
};
