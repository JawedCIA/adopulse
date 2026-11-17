import { useEffect, useRef, useState } from 'react';

import { echarts, themeColor } from '@/lib/charts';

import type { WaitsResponse } from './api';
import { waitChartOptions, type ChartColors } from './wait-chart-options';

function readColors(): ChartColors {
  return {
    p50: themeColor('--app-chart-1', '#00876a'),
    p95: themeColor('--app-chart-2', '#4c58d9'),
    text: themeColor('--ap-fg', '#0a0540'),
    muted: themeColor('--app-muted-fg', '#4b4873'),
    grid: themeColor('--app-border', 'rgba(10, 5, 64, 0.1)'),
    surface: themeColor('--ap-surface', '#ffffff'),
  };
}

/** The theme's chart colors, read again whenever the theme changes. */
function useChartColors(): ChartColors {
  const [colors, setColors] = useState(readColors);
  useEffect(() => {
    const observer = new MutationObserver(() => {
      setColors(readColors());
    });
    observer.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });
    return () => {
      observer.disconnect();
    };
  }, []);
  return colors;
}

/**
 * The wait time chart (F-031). It is drawn for sighted users; the figure's label says what it shows and
 * the "Show as table" view next to it gives every number in text.
 */
export function WaitChart({ data, label }: { data: WaitsResponse; label: string }) {
  const container = useRef<HTMLDivElement>(null);
  const chart = useRef<ReturnType<typeof echarts.init> | null>(null);
  const colors = useChartColors();

  useEffect(() => {
    const element = container.current;
    if (element === null) {
      return;
    }
    // A container with no size yet (hidden, or the test environment) gets a sensible one.
    const instance = echarts.init(
      element,
      undefined,
      element.clientWidth > 0
        ? { renderer: 'svg', height: 288 }
        : { renderer: 'svg', width: 640, height: 288 },
    );
    chart.current = instance;
    // Browsers have ResizeObserver; the test environment does not.
    const resize =
      typeof ResizeObserver === 'undefined'
        ? undefined
        : new ResizeObserver(() => {
            if (element.clientWidth > 0) {
              instance.resize({ width: element.clientWidth, height: 288 });
            }
          });
    resize?.observe(element);
    return () => {
      resize?.disconnect();
      instance.dispose();
      chart.current = null;
    };
  }, []);

  useEffect(() => {
    chart.current?.setOption(waitChartOptions(data, colors), { notMerge: true });
  }, [data, colors]);

  return (
    <div role="img" aria-label={label} className="h-72 w-full">
      <div ref={container} aria-hidden="true" className="h-full w-full" />
    </div>
  );
}
