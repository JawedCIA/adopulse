import { useEffect } from 'react';

type PageHeaderProps = {
  title: string;
  summary?: string;
};

/** The page's h1. It also sets the document title, and can take focus after navigation. */
export function PageHeader({ title, summary }: PageHeaderProps) {
  useEffect(() => {
    document.title = `${title} · AdoPulse`;
  }, [title]);

  return (
    <header className="mb-8">
      <h1 tabIndex={-1} className="text-2xl font-semibold tracking-tight focus-visible:outline-hidden">
        {title}
      </h1>
      {summary === undefined ? null : <p className="mt-1 text-sm text-muted-foreground">{summary}</p>}
    </header>
  );
}
