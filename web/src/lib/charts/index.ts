// Apache ECharts from modular imports (AGENTS.md stack): only the pieces the charts use, so the bundle
// carries no unused chart types. SVG rendering keeps text crisp and scales with the page.
import { BarChart, LineChart, PieChart } from 'echarts/charts';
import { GridComponent, LegendComponent, TooltipComponent } from 'echarts/components';
import * as echarts from 'echarts/core';
import { SVGRenderer } from 'echarts/renderers';

echarts.use([BarChart, LineChart, PieChart, GridComponent, LegendComponent, TooltipComponent, SVGRenderer]);

export { echarts };
export type { EChartsCoreOption as ChartOptions } from 'echarts/core';

/** A CSS custom property's value on the page root, for chart colors that follow the theme. */
export function themeColor(name: string, fallback: string): string {
  const value = getComputedStyle(document.documentElement).getPropertyValue(name).trim();
  return value === '' ? fallback : value;
}
