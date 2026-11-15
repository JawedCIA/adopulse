import { useId, type ReactNode } from 'react';

import { cn } from '@/lib/utils';

export const inputClass =
  'h-10 w-full rounded-lg border border-control-border bg-background/60 px-3 text-sm text-foreground transition-colors duration-(--app-duration-fast) aria-[invalid=true]:border-failure';

type FormFieldProps = {
  label: string;
  hint?: string;
  errors?: readonly string[] | undefined;
  className?: string;
  children: (props: {
    id: string;
    'aria-invalid': boolean;
    'aria-describedby': string | undefined;
  }) => ReactNode;
};

/** A labelled field whose API errors are shown under it and announced through aria-describedby. */
export function FormField({ label, hint, errors, className, children }: FormFieldProps) {
  const id = useId();
  const hintId = `${id}-hint`;
  const errorId = `${id}-error`;
  const hasErrors = errors !== undefined && errors.length > 0;
  const describedBy = [hint === undefined ? null : hintId, hasErrors ? errorId : null]
    .filter(Boolean)
    .join(' ');

  return (
    <div className={cn('flex flex-col gap-1.5', className)}>
      <label htmlFor={id} className="text-sm font-medium">
        {label}
      </label>
      {children({
        id,
        'aria-invalid': hasErrors,
        'aria-describedby': describedBy === '' ? undefined : describedBy,
      })}
      {hint === undefined ? null : (
        <p id={hintId} className="text-xs text-muted-foreground">
          {hint}
        </p>
      )}
      {hasErrors ? (
        <p id={errorId} className="text-sm text-failure">
          {errors.join(' ')}
        </p>
      ) : null}
    </div>
  );
}
