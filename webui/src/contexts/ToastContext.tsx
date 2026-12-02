import { createContext, useCallback, useContext, useMemo, useState } from 'react';
import type { ReactNode } from 'react';
import { Toast } from '../components/Toast';

export type ToastType = 'success' | 'error' | 'info';
export type ShowToast = (message: string, type: ToastType) => void;

const ToastContext = createContext<ShowToast | null>(null);

// One toast slot for action results (saved, failed, ...). Server logs and alerts live in the log panel, not here.
export function ToastProvider({ children }: { children: ReactNode }) {
  const [toast, setToast] = useState<{ message: string; type: ToastType } | null>(null);
  const showToast = useCallback<ShowToast>((message, type) => setToast({ message, type }), []);
  const close = useCallback(() => setToast(null), []);
  const value = useMemo(() => showToast, [showToast]);
  return (
    <ToastContext.Provider value={value}>
      {children}
      {toast && <Toast message={toast.message} type={toast.type} onClose={close} />}
    </ToastContext.Provider>
  );
}

// eslint-disable-next-line react-refresh/only-export-components
export function useToast(): ShowToast {
  const value = useContext(ToastContext);
  if (!value) throw new Error('useToast must be used inside <ToastProvider>');
  return value;
}
