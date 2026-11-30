import { useEffect, type ReactNode } from 'react';

type PageHeaderProps = {
  title: string;
  summary?: string;
  /** Controls beside the title for the whole page, such as its Collection filter (F-077). */
  actions?: ReactNode;
};

/** The page's h1. It also sets the document title, and can take focus after navigation. */
export function PageHeader({ title, summary, actions }: PageHeaderProps) {
  useEffect(() => {
    document.title = `${title} · AdoPulse`;
  }, [title]);

  return (
    <header className="mb-10 flex flex-wrap items-start justify-between gap-4">
      <div className="min-w-0">
        <h1
          tabIndex={-1}
          className="text-3xl font-bold tracking-tight focus-visible:outline-hidden sm:text-4xl"
        >
          {title}
        </h1>
        {summary === undefined ? null : <p className="mt-2 text-base text-muted-foreground">{summary}</p>}
      </div>
      {actions === undefined ? null : <div className="flex flex-col items-end gap-1 pt-1">{actions}</div>}
    </header>
  );
}
