import React from 'react';
import * as Dialog from '@radix-ui/react-dialog';
import { X } from 'lucide-react';

// Radix Dialog gives role=dialog, aria-modal, Escape to close, a focus trap and focus return.
export const Modal: React.FC<{
  isOpen: boolean;
  onClose: () => void;
  title: string;
  children: React.ReactNode;
  wide?: boolean;
  description?: string;
}> = ({ isOpen, onClose, title, children, wide = false, description }) => (
  <Dialog.Root open={isOpen} onOpenChange={open => { if (!open) onClose(); }}>
    <Dialog.Portal>
      <Dialog.Overlay className="fixed inset-0 bg-black/50 z-50" />
      <Dialog.Content
        className={`fixed left-1/2 top-1/2 -translate-x-1/2 -translate-y-1/2 z-50 w-[calc(100%-2rem)] max-h-[90vh] overflow-y-auto rounded-lg bg-white dark:bg-gray-800 p-6 shadow-xl ${wide ? 'max-w-2xl' : 'max-w-md'}`}
      >
        <div className="flex items-center justify-between mb-4">
          <Dialog.Title className="text-xl font-bold text-gray-900 dark:text-white">{title}</Dialog.Title>
          <Dialog.Close aria-label="Close" className="text-gray-500 hover:text-gray-700 dark:hover:text-gray-300 rounded">
            <X className="w-5 h-5" aria-hidden="true" />
          </Dialog.Close>
        </div>
        <Dialog.Description className="sr-only">{description ?? title}</Dialog.Description>
        {children}
      </Dialog.Content>
    </Dialog.Portal>
  </Dialog.Root>
);
