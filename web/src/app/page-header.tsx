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
    <header className="mb-10">
      <h1
        tabIndex={-1}
        className="text-3xl font-bold tracking-tight focus-visible:outline-hidden sm:text-4xl"
      >
        {title}
      </h1>
      {summary === undefined ? null : <p className="mt-2 text-base text-muted-foreground">{summary}</p>}
    </header>
  );
}
