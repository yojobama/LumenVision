import type { ApriltagAdvancedSettings } from '../types';

const inputClass = 'px-2 py-1 text-xs border border-gray-300 dark:border-gray-600 rounded dark:bg-gray-700 dark:text-white';
const labelClass = 'block text-xs text-gray-500 dark:text-gray-400 mb-1';
const hintClass = 'text-xs text-gray-500 dark:text-gray-400';

const SWITCHES = [
  ['hullQuad', 'Partly covered tags', 'Also fits a square to the outline of a shape, so a tag with a covered corner or edge can still be found. Costs some CPU time on busy pictures.'],
  ['polish', 'Polish corners', 'Fits the whole tag to the picture for more precise corners, which steadies the pose. Costs more CPU time per tag.'],
  ['smallTagRescue', 'Small-tag rescue', 'Finds tags smaller than about 24 pixels that the decimated picture loses. Only does something with decimation above 1.'],
] as const;

const MODE_HINTS = [
  'Every result belongs to the newest frame.',
  'The GPU works on the next frame while this one is read: a higher frame rate, and each result arrives one or two frames later.',
  'Follows the tags already found and skips most of the work while the picture changes slowly.',
];

interface Level { decimation: number; box: boolean; min: number; max: number; }

// the text form of the levels (LumenCore's ParseApriltagLevels): "D[b][:min-max]" entries separated by ';'
function parseLevels(text: string): Level[] {
  return text.split(';').filter(Boolean).map(entry => {
    const match = /^(\d)(b?)(?::(\d+)-(\d+))?$/.exec(entry);
    return { decimation: Number(match?.[1] ?? 2), box: match?.[2] === 'b', min: Number(match?.[3] ?? 0), max: Number(match?.[4] ?? 0) };
  });
}

function formatLevels(levels: Level[]): string {
  return levels.map(l => `${l.decimation}${l.box ? 'b' : ''}${l.min || l.max ? `:${l.min}-${l.max}` : ''}`).join(';');
}

// The Vulkan (vkapriltag) detector's own options; applied with the sink's "Apply tuning".
export function VulkanDetectionOptions({ value, onChange }: { value: ApriltagAdvancedSettings; onChange: (next: ApriltagAdvancedSettings) => void }) {
  const levels = parseLevels(value.levels);
  const setLevels = (next: Level[]) => onChange({ ...value, levels: formatLevels(next) });
  const editLevel = (index: number, change: Partial<Level>) => setLevels(levels.map((l, i) => i === index ? { ...l, ...change } : l));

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

      <div>
        <label className={labelClass}>Processing mode</label>
        <select value={value.mode} className={`w-full ${inputClass}`}
          onChange={e => {
            const mode = parseInt(e.target.value);
            onChange({ ...value, mode, levels: mode === 0 ? value.levels : '' });
          }}>
          <option value={0}>Synchronous</option>
          <option value={1}>Pipelined</option>
          <option value={2}>Tracking</option>
        </select>
        <p className={hintClass}>{MODE_HINTS[value.mode]}</p>
      </div>

      {value.mode === 1 && (
        <div>
          <label className={labelClass}>Frames in flight</label>
          <select value={value.pipelineDepth} className={`w-full ${inputClass}`}
            onChange={e => onChange({ ...value, pipelineDepth: parseInt(e.target.value) })}>
            <option value={1}>1</option>
            <option value={2}>2</option>
          </select>
        </div>
      )}

      {value.mode === 2 && (
        <label className="flex items-center gap-2 text-xs text-gray-700 dark:text-gray-300"
          title="New tags are searched for on a second thread, so no frame waits for the search; a tag that comes into view is reported a little later.">
          <input type="checkbox" checked={value.trackingAsync} onChange={e => onChange({ ...value, trackingAsync: e.target.checked })} />
          Search for new tags in the background
        </label>
      )}

      {value.mode === 0 && (
        <div className="space-y-1">
          <span className={labelClass}>Multi-level search</span>
          <p className={hintClass}>
            Searches the picture at several decimations, each for its own range of tag sizes (pixels, 0 = no limit). With no levels, the quad
            decimate setting is used.
          </p>
          {levels.map((level, index) => (
            <div key={index} className="flex items-center gap-1">
              <select value={level.decimation} aria-label="Level decimation" className={inputClass}
                onChange={e => editLevel(index, { decimation: parseInt(e.target.value) })}>
                {[1, 2, 3, 4].map(d => <option key={d} value={d}>÷{d}</option>)}
              </select>
              <label className="flex items-center gap-1 text-xs text-gray-700 dark:text-gray-300" title="Average each block of pixels instead of taking one of them.">
                <input type="checkbox" checked={level.box} onChange={e => editLevel(index, { box: e.target.checked })} />
                avg
              </label>
              {(['min', 'max'] as const).map(bound => (
                <input key={bound} type="number" min={0} step={1} value={level[bound]} aria-label={`Level ${bound} tag size`} title={`${bound} tag side`}
                  className={`w-14 ${inputClass}`} onChange={e => editLevel(index, { [bound]: Math.max(0, parseInt(e.target.value) || 0) })} />
              ))}
              <button type="button" aria-label="Remove level" className="text-xs px-1 text-gray-500 hover:text-red-500"
                onClick={() => setLevels(levels.filter((_, i) => i !== index))}>✕</button>
            </div>
          ))}
          {levels.length < 4 && (
            <button type="button" className="text-xs underline text-gray-600 dark:text-gray-300"
              onClick={() => setLevels([...levels, { decimation: levels.length === 0 ? 1 : 4, box: false, min: 0, max: 0 }])}>
              Add level
            </button>
          )}
        </div>
      )}
    </div>
  );
}
