import { useEffect, useRef } from 'react';

// Calls `task` every `ms` while `enabled` and the tab is visible (it does not call it immediately; do that where it is needed).
// The latest `task` is always the one called, so callers need not memoise it.
export function usePolling(task: () => void, ms: number, enabled = true) {
  const latest = useRef(task);
  useEffect(() => { latest.current = task; });
  useEffect(() => {
    if (!enabled) return;
    const timer = setInterval(() => { if (!document.hidden) latest.current(); }, ms);
    return () => clearInterval(timer);
  }, [ms, enabled]);
}
