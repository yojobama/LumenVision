import React, { useEffect, useState } from 'react';
import { CheckCircle, AlertCircle, XCircle, X } from 'lucide-react';
import type { ToastProps } from '../types';

const STYLE = {
  success: { box: 'bg-green-600', icon: CheckCircle },
  error: { box: 'bg-red-600', icon: XCircle },
  info: { box: 'bg-blue-600', icon: AlertCircle },
} as const;

// Announced to screen readers (role status, or alert for errors). The 5 s timer pauses while the pointer is over it and
// restarts when a new message replaces it.
export const Toast: React.FC<ToastProps> = ({ message, type, onClose }) => {
  const [paused, setPaused] = useState(false);

  useEffect(() => {
    if (paused) return;
    const timer = setTimeout(onClose, 5000);
    return () => clearTimeout(timer);
  }, [onClose, paused, message]);

  const style = STYLE[type as keyof typeof STYLE] ?? STYLE.info;
  const Icon = style.icon;
  return (
    <div
      role={type === 'error' ? 'alert' : 'status'}
      aria-live={type === 'error' ? 'assertive' : 'polite'}
      onMouseEnter={() => setPaused(true)}
      onMouseLeave={() => setPaused(false)}
      className={`fixed top-4 right-4 ${style.box} text-white px-4 py-2 rounded-lg shadow-lg z-[60] animate-slide-up max-w-md`}
    >
      <div className="flex items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <Icon className="w-4 h-4 shrink-0" aria-hidden="true" />
          <span>{message}</span>
        </div>
        <button onClick={onClose} aria-label="Dismiss notification" className="text-white/80 hover:text-white">
          <X className="w-4 h-4" aria-hidden="true" />
        </button>
      </div>
    </div>
  );
};
