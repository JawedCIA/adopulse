import { Activity } from 'lucide-react';
import { useLayoutEffect, useMemo, useRef, useState } from 'react';

import type { PlatformHealth } from '@/features/platform/api';
import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';

import { wallType } from './wall-layout';
import { hasResponseData, responseSummary, wallResponseOptions } from './wall-response';

/** The 24-hour platform health query as the wall holds it: shared by the main screen and the Platform scene. */
export type ResponseQuery = { data: PlatformHealth | undefined; isPending: boolean; isError: boolean };

/**
 * "Response time, last 24 h" (F-097): p95 and p50 from the Platform page's API, drawn to fill its box. Loading,
 * error, and no-checks-yet each say so in words; the chart's numbers are its label for screen readers.
 */
export function WallResponseChart({
  response,
  viewportHeight,
  scale = 1,
}: {
  response: ResponseQuery;
  viewportHeight: number;
  /** Larger labels for the Platform scene. */
  scale?: number;
}) {
  const area = useRef<HTMLDivElement>(null);
  const [height, setHeight] = useState(160);
  useLayoutEffect(() => {
    const element = area.current;
    if (element === null || typeof ResizeObserver === 'undefined') {
      return;
    }
    const observer = new ResizeObserver(([entry]) => {
      if (entry !== undefined && entry.contentRect.height > 0) {
        setHeight(Math.floor(entry.contentRect.height));
      }
    });
    observer.observe(element);
    return () => {
      observer.disconnect();
    };
  }, []);
  const colors = useThemeValues(() => ({
    p50: themeColor('--app-chart-2', '#4c58d9'),
    p95: themeColor('--app-chart-1', '#0f9488'),
    text: themeColor('--ap-fg', '#14142b'),
    muted: themeColor('--app-muted-fg', '#5c5c76'),
    grid: themeColor('--app-glass-border', '#d9d9e3'),
    surface: themeColor('--ap-surface', '#ffffff'),
  }));
  const points = response.data?.timeline;
  const fontPx = Math.round((viewportHeight * 1.3 * scale) / 100);
  const options = useMemo(
    () => (points === undefined ? null : wallResponseOptions(points, colors, fontPx)),
    [points, colors, fontPx],
  );

  return (
    <section
      aria-labelledby="wall-response"
      className="flex h-full min-h-0 flex-col gap-[calc(0.6*var(--wu))]"
    >
      <h2
        id="wall-response"
        className="flex items-center gap-[calc(0.8*var(--wu))] font-semibold"
        style={{ fontSize: `calc(${wallType.label} * ${String(scale)})` }}
      >
        <Activity aria-hidden="true" className="size-[1em] shrink-0" />
        Response time, last 24 h
      </h2>
      <div ref={area} className="min-h-0 flex-1">
        {body()}
      </div>
    </section>
  );

  function body() {
    if (response.isPending && response.data === undefined) {
      return <Note>Loading response time…</Note>;
    }
    if (response.isError && response.data === undefined) {
      return <Note role="alert">Response time could not load. The wall tries again by itself.</Note>;
    }
    if (points === undefined || options === null || !hasResponseData(points)) {
      return <Note>No checks of the server yet.</Note>;
    }
    // A new height draws a new chart (the chart sets its size when it is made), so the lines are drawn again too.
    const chartHeight = Math.max(60, height);
    return <Chart key={chartHeight} options={options} label={responseSummary(points)} height={chartHeight} />;
  }
}

function Note({ children, role }: { children: React.ReactNode; role?: 'alert' }) {
  return (
    <p role={role} className="text-muted-foreground" style={{ fontSize: wallType.small }}>
      {children}
    </p>
  );
}
