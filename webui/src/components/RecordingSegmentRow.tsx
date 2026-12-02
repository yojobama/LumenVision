import React from 'react';
import { Download, FolderInput, Trash2 } from 'lucide-react';
import { api } from '../services/ApiService';
import type { RecordSegment } from '../types';

// One recorded file: its size and time, with download, "use as a Video File source" and delete.
export const RecordingSegmentRow: React.FC<{
  sinkId: number; segment: RecordSegment; promoting: boolean; onPromote: () => void; onDelete: () => void;
}> = ({ sinkId, segment, promoting, onPromote, onDelete }) => (
  <div className="flex items-center justify-between text-xs bg-gray-50 dark:bg-gray-700 rounded px-2 py-1.5 gap-2">
    <span className="truncate flex-1" title={segment.FileName}>{segment.FileName}</span>
    <span className="text-gray-500 dark:text-gray-400 whitespace-nowrap">{(segment.SizeBytes / (1024 * 1024)).toFixed(1)} MB</span>
    <span className="text-gray-400 whitespace-nowrap hidden sm:inline">{new Date(segment.LastWriteTimeUtc).toLocaleString()}</span>
    <a href={api.getRecordSinkDownloadUrl(sinkId, segment.FileName)} className="text-blue-600 hover:text-blue-700" aria-label={`Download ${segment.FileName}`} title="Download">
      <Download className="w-4 h-4" aria-hidden="true" />
    </a>
    <button onClick={onPromote} disabled={promoting} className="text-blue-600 hover:text-blue-700 disabled:opacity-50" aria-label={`Use ${segment.FileName} as a Video File source`} title="Use as a Video File source">
      <FolderInput className="w-4 h-4" aria-hidden="true" />
    </button>
    <button onClick={onDelete} className="text-red-600 hover:text-red-700" aria-label={`Delete ${segment.FileName}`} title="Delete">
      <Trash2 className="w-4 h-4" aria-hidden="true" />
    </button>
  </div>
);
