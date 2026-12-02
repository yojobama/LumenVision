import React from 'react';
import { Loader2 } from 'lucide-react';
import type { LucideIcon } from 'lucide-react';

// Width policy: pages use the whole content area. `narrow` is for step-by-step flows (wizards) that read badly when stretched.
export const Page: React.FC<{ width?: 'full' | 'narrow'; children: React.ReactNode; className?: string }> = ({ width = 'full', children, className = '' }) => (
  <div className={`w-full space-y-6 ${width === 'narrow' ? 'max-w-5xl mx-auto' : ''} ${className}`}>{children}</div>
);

export const PageHeader: React.FC<{ title: string; subtitle?: string; icon?: LucideIcon; actions?: React.ReactNode }> = ({ title, subtitle, icon: Icon, actions }) => (
  <div className="flex flex-wrap items-start justify-between gap-3">
    <div>
      <h1 className="text-2xl font-bold text-gray-900 dark:text-white flex items-center gap-2">
        {Icon && <Icon className="w-6 h-6" aria-hidden="true" />}
        {title}
      </h1>
      {subtitle && <p className="mt-1 text-sm text-gray-500 dark:text-gray-400">{subtitle}</p>}
    </div>
    {actions && <div className="flex items-center gap-2">{actions}</div>}
  </div>
);

export const Spinner: React.FC<{ label?: string; className?: string }> = ({ label = 'Loading', className = '' }) => (
  <div role="status" className={`flex items-center justify-center gap-2 text-gray-500 dark:text-gray-400 py-8 ${className}`}>
    <Loader2 className="w-5 h-5 animate-spin" aria-hidden="true" />
    <span className="text-sm">{label}...</span>
  </div>
);

export const EmptyState: React.FC<{ icon?: LucideIcon; title: string; hint?: string; action?: React.ReactNode }> = ({ icon: Icon, title, hint, action }) => (
  <div className="text-center py-12 px-4">
    {Icon && <Icon className="w-10 h-10 mx-auto mb-3 text-gray-400" aria-hidden="true" />}
    <p className="text-gray-700 dark:text-gray-200 font-medium">{title}</p>
    {hint && <p className="mt-1 text-sm text-gray-500 dark:text-gray-400">{hint}</p>}
    {action && <div className="mt-4">{action}</div>}
  </div>
);

export const ErrorState: React.FC<{ message: string; onRetry?: () => void }> = ({ message, onRetry }) => (
  <div role="alert" className="rounded-lg border border-red-300 dark:border-red-800 bg-red-50 dark:bg-red-950 p-4 text-sm text-red-800 dark:text-red-200 flex items-center justify-between gap-3">
    <span>{message}</span>
    {onRetry && <button onClick={onRetry} className="underline font-medium">Retry</button>}
  </div>
);
