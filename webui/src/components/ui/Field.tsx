import React, { useId } from 'react';

export const inputClass =
  'block w-full rounded-lg border border-gray-300 dark:border-gray-600 bg-white dark:bg-gray-700 px-3 py-2 text-sm text-gray-900 dark:text-gray-100 placeholder-gray-400 disabled:opacity-60 aria-[invalid=true]:border-red-500';

// A label, an optional hint and error text around one control. The control gets the id, aria-describedby and aria-invalid.
export const Field: React.FC<{
  label: string;
  hint?: string;
  error?: string | null;
  children: React.ReactElement<React.HTMLAttributes<HTMLElement>>;
  className?: string;
}> = ({ label, hint, error, children, className = '' }) => {
  const id = useId();
  const noteId = `${id}-note`;
  const control = React.cloneElement(children, {
    id,
    'aria-invalid': error ? true : undefined,
    'aria-describedby': error || hint ? noteId : undefined,
  });
  return (
    <div className={className}>
      <label htmlFor={id} className="block text-sm font-medium text-gray-700 dark:text-gray-300 mb-1">{label}</label>
      {control}
      {(error || hint) && (
        <p id={noteId} role={error ? 'alert' : undefined} className={`mt-1 text-xs ${error ? 'text-red-600 dark:text-red-400' : 'text-gray-500 dark:text-gray-400'}`}>
          {error || hint}
        </p>
      )}
    </div>
  );
};

export const Input = React.forwardRef<HTMLInputElement, React.InputHTMLAttributes<HTMLInputElement>>(
  ({ className = '', ...rest }, ref) => <input ref={ref} className={`${inputClass} ${className}`} {...rest} />,
);
Input.displayName = 'Input';

export const Select = React.forwardRef<HTMLSelectElement, React.SelectHTMLAttributes<HTMLSelectElement>>(
  ({ className = '', ...rest }, ref) => <select ref={ref} className={`${inputClass} ${className}`} {...rest} />,
);
Select.displayName = 'Select';

export const Textarea = React.forwardRef<HTMLTextAreaElement, React.TextareaHTMLAttributes<HTMLTextAreaElement>>(
  ({ className = '', ...rest }, ref) => <textarea ref={ref} className={`${inputClass} ${className}`} {...rest} />,
);
Textarea.displayName = 'Textarea';
