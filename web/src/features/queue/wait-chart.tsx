import { useMemo } from 'react';

import { themeColor } from '@/lib/charts';
import { Chart, useThemeValues } from '@/lib/charts/chart';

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

/** The wait time chart (F-031); the "Show as table" view next to it gives every number in text. */
export function WaitChart({ data, label }: { data: WaitsResponse; label: string }) {
  const colors = useThemeValues(readColors);
  const options = useMemo(() => waitChartOptions(data, colors), [data, colors]);
  return <Chart options={options} label={label} height={288} />;
}
