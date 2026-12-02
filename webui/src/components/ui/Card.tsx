import React from 'react';

// The one panel style.
export const Card: React.FC<React.HTMLAttributes<HTMLElement> & { title?: string; actions?: React.ReactNode; padded?: boolean }> = ({
  title, actions, padded = true, className = '', children, ...rest
}) => (
  <section className={`bg-white dark:bg-gray-800 rounded-lg border border-gray-200 dark:border-gray-700 shadow-sm ${padded ? 'p-5' : ''} ${className}`} {...rest}>
    {(title || actions) && (
      <div className="flex items-center justify-between gap-3 mb-4">
        {title && <h2 className="text-base font-semibold text-gray-900 dark:text-white">{title}</h2>}
        {actions && <div className="flex items-center gap-2">{actions}</div>}
      </div>
    )}
    {children}
  </section>
);
