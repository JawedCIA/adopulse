import { CircleCheck, TriangleAlert } from 'lucide-react';
import { useEffect, useState } from 'react';

import { cn } from '@/lib/utils';

import { bannerAt, emptyAttention, nextAttention, type Problem } from './attention';
import { wallType } from './wall-layout';

/**
 * A full-width red banner while anything needs attention (F-086): one problem at a time, rotating every 8 s, pulsing
 * unless reduced motion is asked for; a cleared problem shows "Resolved" in green for 60 s.
 */
export function AttentionBanner({ problems }: { problems: Problem[] }) {
  const [now, setNow] = useState(() => Date.now());
  const [state, setState] = useState(emptyAttention);
  useEffect(() => {
    const timer = window.setInterval(() => {
      setNow(Date.now());
    }, 1000);
    return () => {
      window.clearInterval(timer);
    };
  }, []);
  // Follow the problems as they change, while rendering (React's pattern for state that tracks props).
  const signature = problems.map((problem) => `${problem.key}=${problem.reason}`).join('|');
  const [seen, setSeen] = useState<string | null>(null);
  if (seen !== signature) {
    setSeen(signature);
    setState(nextAttention(state, problems, now));
  }

  const banner = bannerAt(state, now);
  if (banner.kind === 'none') {
    return null;
  }
  const resolved = banner.kind === 'resolved';
  return (
    <section
      aria-label="Attention"
      aria-live="polite"
      data-kind={banner.kind}
      className={cn(
        'flex items-center gap-[calc(2*var(--wu))] rounded-2xl border-2 px-[calc(2.5*var(--wu))] py-[calc(0.6*var(--wu))]',
        resolved
          ? 'border-success bg-success/15 text-success'
          : 'border-failure bg-failure/20 text-failure motion-safe:animate-pulse',
      )}
    >
      {resolved ? (
        <CircleCheck aria-hidden="true" className="size-[calc(3.6*var(--wu))] shrink-0" />
      ) : (
        <TriangleAlert aria-hidden="true" className="size-[calc(3.6*var(--wu))] shrink-0" />
      )}
      <p className="min-w-0 flex-1 truncate leading-snug" style={{ fontSize: wallType.figure }}>
        <span className="font-bold">
          {resolved ? `Resolved: ${banner.problem.label}` : banner.problem.label}
        </span>
        {!resolved && <span className="text-foreground">{` · ${banner.problem.reason}`}</span>}
      </p>
      {banner.kind === 'problem' && banner.of > 1 && (
        <span className="shrink-0 font-semibold tabular-nums" style={{ fontSize: wallType.label }}>
          {`${String(banner.position)} of ${String(banner.of)}`}
        </span>
      )}
    </section>
  );
}
