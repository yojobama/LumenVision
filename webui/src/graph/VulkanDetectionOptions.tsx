import type { ApriltagAdvancedSettings } from '../types';

const inputClass = 'px-2 py-1 text-xs border border-gray-300 dark:border-gray-600 rounded dark:bg-gray-700 dark:text-white';
const labelClass = 'block text-xs text-gray-500 dark:text-gray-400 mb-1';
const hintClass = 'text-xs text-gray-500 dark:text-gray-400';

interface OptionsProps { value: ApriltagAdvancedSettings; onChange: (next: ApriltagAdvancedSettings) => void; }

const SWITCHES = [
  ['hullQuad', 'Partly covered tags', 'Also fits a square to the outline of a shape, so a tag with a covered corner or edge can still be found. Costs some CPU time on busy pictures.'],
  ['polish', 'Polish corners', 'Fits the whole tag to the picture for more precise corners, which steadies the pose. Costs more CPU time per tag.'],
  ['smallTagRescue', 'Small-tag rescue', 'Finds tags smaller than about 24 pixels that the decimated picture loses. Only does something with decimation above 1.'],
] as const;

// The Vulkan (vkapriltag) detector's main options; applied with the sink's "Apply tuning".
export function VulkanDetectionOptions({ value, onChange }: OptionsProps) {
  return (
    <div className="space-y-2">
      {SWITCHES.map(([key, label, hint]) => (
        <div key={key}>
          <label className="flex items-center gap-2 text-xs text-gray-700 dark:text-gray-300">
            <input type="checkbox" checked={value[key]} onChange={e => onChange({ ...value, [key]: e.target.checked })} />
            {label}
          </label>
          <p className={hintClass}>{hint}</p>
        </div>
      ))}

      {/* pipelined mode and the multi-level search are API-only: a node that has one says so */}
      {(value.mode === 1 || value.levels !== '') && (
        <p className={hintClass}>
          This node uses {value.mode === 1 ? 'pipelined mode' : 'a multi-level search'}, set through the API.{' '}
          <button type="button" className="underline" onClick={() => onChange({ ...value, mode: 0, pipelineDepth: 1, levels: '' })}>
            Reset to normal
          </button>
        </p>
      )}

      <label className="flex items-center gap-2 text-xs text-gray-700 dark:text-gray-300">
        <input type="checkbox" checked={value.mode === 2}
          onChange={e => onChange({ ...value, mode: e.target.checked ? 2 : 0, levels: '' })} />
        Tracking
      </label>
      <p className={hintClass}>Follows the tags already found and skips most of the work while the picture changes slowly.</p>
      {value.mode === 2 && (
        <label className="flex items-center gap-2 text-xs text-gray-700 dark:text-gray-300"
          title="New tags are searched for on a second thread, so no frame waits for the search; a tag that comes into view is reported a little later.">
          <input type="checkbox" checked={value.trackingAsync} onChange={e => onChange({ ...value, trackingAsync: e.target.checked })} />
          Search for new tags in the background
        </label>
      )}
    </div>
  );
}

const BLOB_FILTERS = [
  ['minWhiteBlackDiff', 'Edge contrast (grey levels, 0 = default)', 'How much two neighbouring pixels must differ to count as an edge. Raising it drops faint edges before the quad fit.'],
  ['minClusterPixels', 'Smallest blob (pixels, 0 = default)', 'A connected group of edge pixels needs at least this many pixels to be fitted as a quad. Raising it drops clutter, which is what makes the CPU quad fit slow.'],
  ['minTagPixels', 'Smallest tag side (pixels, 0 = off)', 'The smallest tag side, in full-resolution pixels, you need to detect; it raises the blob minimum to match.'],
] as const;

// The Vulkan detector's filters and speed settings, for the Advanced section.
export function VulkanAdvancedOptions({ value, onChange, refineEdges }: OptionsProps & { refineEdges: boolean }) {
  const number = (key: 'probeMargin' | typeof BLOB_FILTERS[number][0], label: string, hint: string, disabled = false) => (
    <div key={key}>
      <label className={labelClass}>{label}</label>
      <input type="number" min={0} step={1} value={value[key]} title={hint} disabled={disabled}
        onChange={e => onChange({ ...value, [key]: Math.max(0, parseInt(e.target.value) || 0) })}
        className={`w-full disabled:opacity-50 ${inputClass}`} />
    </div>
  );
  const speed = (key: 'gpuRefine' | 'gpuPolish' | 'cpuThreshold', label: string, hint: string, disabled = false) => (
    <label key={key} className={`flex items-center gap-2 text-xs text-gray-700 dark:text-gray-300 ${disabled ? 'opacity-50' : ''}`} title={hint}>
      <input type="checkbox" checked={value[key]} disabled={disabled} onChange={e => onChange({ ...value, [key]: e.target.checked })} />
      {label}
    </label>
  );
  const sync = value.mode === 0;
  return (
    <div className="space-y-2">
      {number('probeMargin', 'Refine margin cutoff', 'Quads whose decision margin before edge refinement is below this many grey levels skip refinement, which saves CPU time on frames full of non-tag shapes. 0 refines every quad.', !refineEdges)}
      {BLOB_FILTERS.map(([key, label, hint]) => number(key, label, hint))}
      {speed('gpuRefine', 'Refine corners on the GPU', 'Moves part of the corner refinement to the GPU on crowded frames (about 16 tags or more). Integrated GPUs, without tracking. Made no measurable difference on an Orange Pi 5.', !sync)}
      {speed('gpuPolish', 'Polish on the GPU', 'With Polish corners on: moves part of the polish to the GPU on crowded frames (about 16 tags or more). Integrated GPUs, without tracking.', !sync || !value.polish)}
      {speed('cpuThreshold', 'Threshold on the CPU', 'Does the black-and-white step on the CPU instead of the GPU. Measured to make little difference on the Orange Pi 5.')}
    </div>
  );
}
