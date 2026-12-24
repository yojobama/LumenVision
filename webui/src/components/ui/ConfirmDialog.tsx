import React, { createContext, useCallback, useContext, useRef, useState } from 'react';
import * as Dialog from '@radix-ui/react-dialog';
import { Button } from './Button';

export interface ConfirmOptions {
  title: string;
  message?: React.ReactNode;
  confirmLabel?: string;
  cancelLabel?: string;
  danger?: boolean;
}
type Confirm = (options: ConfirmOptions) => Promise<boolean>;

export interface ChooseOptions { title: string; message?: React.ReactNode; choices: string[] }
type Choose = (options: ChooseOptions) => Promise<string | null>;

// Left/Right (and Up/Down) move focus between the buttons of a dialog's action row, wrapping at the ends, so a dialog can be driven from the keyboard
// without Tab. Radix already focuses the first button (Cancel) when the dialog opens, so Enter never confirms by accident.
function arrowNavigation(e: React.KeyboardEvent<HTMLElement>) {
  const step = e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : e.key === 'ArrowLeft' || e.key === 'ArrowUp' ? -1 : 0;
  if (step === 0) return;
  const buttons = Array.from(e.currentTarget.querySelectorAll<HTMLButtonElement>('button:not(:disabled)'));
  if (buttons.length < 2) return;
  const at = buttons.indexOf(document.activeElement as HTMLButtonElement);
  e.preventDefault();
  buttons[(at + step + buttons.length) % buttons.length].focus();
}

const ConfirmContext = createContext<Confirm | null>(null);
const ChooseContext = createContext<Choose | null>(null);

// `await confirm({...})` replaces window.confirm(): themed, keyboard-accessible, and the button names the action.
export function ConfirmProvider({ children }: { children: React.ReactNode }) {
  const [options, setOptions] = useState<ConfirmOptions | null>(null);
  const resolver = useRef<((value: boolean) => void) | null>(null);

  const confirm = useCallback<Confirm>(opts => new Promise<boolean>(resolve => {
    resolver.current?.(false);
    resolver.current = resolve;
    setOptions(opts);
  }), []);

  // a pick-one question: resolves to the chosen label, or null when dismissed
  const [choice, setChoice] = useState<ChooseOptions | null>(null);
  const chooser = useRef<((value: string | null) => void) | null>(null);
  const choose = useCallback<Choose>(opts => new Promise<string | null>(resolve => {
    chooser.current?.(null);
    chooser.current = resolve;
    setChoice(opts);
  }), []);
  const settleChoice = (value: string | null) => {
    chooser.current?.(value);
    chooser.current = null;
    setChoice(null);
  };

  const settle = (value: boolean) => {
    resolver.current?.(value);
    resolver.current = null;
    setOptions(null);
  };

  return (
    <ConfirmContext.Provider value={confirm}>
      <ChooseContext.Provider value={choose}>
      {children}
      <Dialog.Root open={options !== null} onOpenChange={open => { if (!open) settle(false); }}>
        <Dialog.Portal>
          <Dialog.Overlay className="fixed inset-0 bg-black/50 z-[70]" />
          <Dialog.Content className="fixed left-1/2 top-1/2 -translate-x-1/2 -translate-y-1/2 z-[70] w-[calc(100%-2rem)] max-w-sm rounded-lg bg-white dark:bg-gray-800 p-6 shadow-xl">
            <Dialog.Title className="text-lg font-semibold text-gray-900 dark:text-white">{options?.title}</Dialog.Title>
            <Dialog.Description className="mt-2 text-sm text-gray-600 dark:text-gray-300">{options?.message}</Dialog.Description>
            <div className="mt-6 flex justify-end gap-2" role="group" onKeyDown={arrowNavigation}>
              <Button variant="secondary" onClick={() => settle(false)}>{options?.cancelLabel ?? 'Cancel'}</Button>
              <Button variant={options?.danger ? 'danger' : 'primary'} onClick={() => settle(true)}>{options?.confirmLabel ?? 'Confirm'}</Button>
            </div>
          </Dialog.Content>
        </Dialog.Portal>
      </Dialog.Root>
      <Dialog.Root open={choice !== null} onOpenChange={open => { if (!open) settleChoice(null); }}>
        <Dialog.Portal>
          <Dialog.Overlay className="fixed inset-0 bg-black/50 z-[70]" />
          <Dialog.Content className="fixed left-1/2 top-1/2 -translate-x-1/2 -translate-y-1/2 z-[70] w-[calc(100%-2rem)] max-w-sm rounded-lg bg-white dark:bg-gray-800 p-6 shadow-xl">
            <Dialog.Title className="text-lg font-semibold text-gray-900 dark:text-white">{choice?.title}</Dialog.Title>
            <Dialog.Description className="mt-2 text-sm text-gray-600 dark:text-gray-300">{choice?.message}</Dialog.Description>
            <div className="mt-6 flex justify-end gap-2" role="group" onKeyDown={arrowNavigation}>
              <Button variant="ghost" onClick={() => settleChoice(null)}>Cancel</Button>
              {choice?.choices.map(label => <Button key={label} variant="primary" onClick={() => settleChoice(label)}>{label}</Button>)}
            </div>
          </Dialog.Content>
        </Dialog.Portal>
      </Dialog.Root>
      </ChooseContext.Provider>
    </ConfirmContext.Provider>
  );
}

// eslint-disable-next-line react-refresh/only-export-components
export function useConfirm(): Confirm {
  const value = useContext(ConfirmContext);
  if (!value) throw new Error('useConfirm must be used inside <ConfirmProvider>');
  return value;
}

// eslint-disable-next-line react-refresh/only-export-components
export function useChoose(): Choose {
  const value = useContext(ChooseContext);
  if (!value) throw new Error('useChoose must be used inside <ConfirmProvider>');
  return value;
}
