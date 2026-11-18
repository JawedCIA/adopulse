import type { ChartOptions } from '@/lib/charts';

import type { TypeCounts } from './api';
import { categoryLook, knownCategories } from './categories';

/**
 * Work item types as horizontal bars stacked by state category (F-040): known categories in workflow order,
 * then any other category the server sent. Segments are separated by a gap in the surface color. The
 * largest type sits on top.
 */
export function typeChartOptions(
  types: TypeCounts[],
  colorOf: (category: string) => string,
  surface: string,
): ChartOptions {
  const ordered = [...types].sort((a, b) => a.total - b.total || b.type.localeCompare(a.type));
  const present = new Set(types.flatMap((type) => type.categories.map((category) => category.category)));
  const others = [...present]
    .filter((category) => !(knownCategories as readonly string[]).includes(category))
    .sort();
  const categories = [...knownCategories.filter((category) => present.has(category)), ...others];

  return {
    animation: false,
    grid: { left: 8, right: 16, top: 36, bottom: 8, containLabel: true },
    legend: { top: 0, left: 0, data: categories.map((category) => categoryLook(category).label) },
    tooltip: {
      trigger: 'axis',
      axisPointer: { type: 'shadow' },
      // Drawn inside the chart: no HTML is injected into the page (the CSP allows no inline styles).
      renderMode: 'richText',
      backgroundColor: surface,
    },
    xAxis: { type: 'value', minInterval: 1 },
    yAxis: { type: 'category', data: ordered.map((type) => type.type) },
    series: categories.map((category) => ({
      name: categoryLook(category).label,
      type: 'bar',
      stack: 'total',
      barMaxWidth: 28,
      itemStyle: { color: colorOf(category), borderColor: surface, borderWidth: 2, borderRadius: 2 },
      data: ordered.map((type) => type.categories.find((count) => count.category === category)?.count ?? 0),
    })),
  };
}
