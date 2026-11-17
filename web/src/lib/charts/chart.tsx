import { useEffect, useRef, useState } from 'react';

import { echarts, type ChartOptions } from './index';

/**
 * Reads values from the theme (for example chart colors from CSS custom properties) and reads them
 * again whenever the theme changes.
 */
export function useThemeValues<T>(read: () => T): T {
  const [values, setValues] = useState(read);
  useEffect(() => {
    const observer = new MutationObserver(() => {
      setValues(read());
    });
    observer.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });
    return () => {
      observer.disconnect();
    };
    // The reader is fixed for the component's life.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  return values;
}

/**
 * One ECharts chart, drawn as SVG. It is drawn for sighted users: the figure's label says what it
 * shows, and every chart offers its numbers as text beside it or in a table view.
 */
export function Chart({ options, label, height }: { options: ChartOptions; label: string; height: number }) {
  const container = useRef<HTMLDivElement>(null);
  const chart = useRef<ReturnType<typeof echarts.init> | null>(null);

  useEffect(() => {
    const element = container.current;
    if (element === null) {
      return;
    }
    // A container with no size yet (hidden, or the test environment) gets a sensible one.
    const instance = echarts.init(
      element,
      undefined,
      element.clientWidth > 0 ? { renderer: 'svg', height } : { renderer: 'svg', width: 640, height },
    );
    chart.current = instance;
    // Browsers have ResizeObserver; the test environment does not.
    const resize =
      typeof ResizeObserver === 'undefined'
        ? undefined
        : new ResizeObserver(() => {
            if (element.clientWidth > 0) {
              instance.resize({ width: element.clientWidth, height });
            }
          });
    resize?.observe(element);
    return () => {
      resize?.disconnect();
      instance.dispose();
      chart.current = null;
    };
  }, [height]);

  useEffect(() => {
    chart.current?.setOption(options, { notMerge: true });
  }, [options]);

  return (
    <div role="img" aria-label={label} className="w-full" style={{ height }}>
      <div ref={container} aria-hidden="true" className="h-full w-full" />
    </div>
  );
}
