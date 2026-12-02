import React from 'react';
import { Card } from './ui';

// A titled block of the settings page.
export const SettingsSection: React.FC<{ title: string; hint?: string; children: React.ReactNode }> = ({ title, hint, children }) => (
  <Card className="space-y-4">
    <div>
      <h3 className="text-base font-semibold text-gray-900 dark:text-white">{title}</h3>
      {hint && <p className="text-xs text-gray-500 dark:text-gray-400 mt-1">{hint}</p>}
    </div>
    {children}
  </Card>
);
