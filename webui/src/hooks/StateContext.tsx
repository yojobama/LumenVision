import { createContext, useContext } from 'react';
import type { ReactNode } from 'react';
import type { StateSnapshot } from '../types';
import { useStateSocket } from './useStateSocket';

interface StateValue {
  snapshot: StateSnapshot | null;
  connected: boolean;
}

const StateContext = createContext<StateValue | null>(null);

// One /ws/state connection for the whole app. Every page reads it through useSnapshot(); calling useStateSocket() directly
// would open another socket.
export function StateProvider({ children }: { children: ReactNode }) {
  const value = useStateSocket();
  return <StateContext.Provider value={value}>{children}</StateContext.Provider>;
}

// eslint-disable-next-line react-refresh/only-export-components
export function useSnapshot(): StateValue {
  const value = useContext(StateContext);
  if (!value) throw new Error('useSnapshot must be used inside <StateProvider>');
  return value;
}
