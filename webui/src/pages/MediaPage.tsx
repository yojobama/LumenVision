import React from 'react';
import { NavLink, Navigate, Route, Routes } from 'react-router-dom';
import { Film } from 'lucide-react';
import { RecordingsPage } from './RecordingsPage';
import { SnapshotsPage } from './SnapshotsPage';
import { Page, PageHeader } from '../components/ui';

const tab = ({ isActive }: { isActive: boolean }) =>
  `px-4 py-2 text-sm font-medium border-b-2 -mb-px ${isActive ? 'border-blue-500 text-blue-600 dark:text-blue-400' : 'border-transparent text-gray-500 hover:text-gray-700 dark:text-gray-400 dark:hover:text-gray-300'}`;

// Everything the device saved: video recordings and still snapshots.
export const MediaPage: React.FC = () => (
  <Page>
    <PageHeader title="Media" icon={Film} subtitle="Recordings and snapshots saved on the coprocessor" />
    <div className="flex border-b border-gray-200 dark:border-gray-700" role="tablist">
      <NavLink to="/media/recordings" className={tab}>Recordings</NavLink>
      <NavLink to="/media/snapshots" className={tab}>Snapshots</NavLink>
    </div>
    <Routes>
      <Route index element={<Navigate to="recordings" replace />} />
      <Route path="recordings" element={<RecordingsPage />} />
      <Route path="snapshots" element={<SnapshotsPage />} />
    </Routes>
  </Page>
);
