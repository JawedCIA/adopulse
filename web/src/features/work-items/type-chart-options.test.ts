import { describe, expect, it } from 'vitest';

import type { TypeCounts } from './api';
import { typeChartOptions } from './type-chart-options';

const colorOf = (category: string) => `color-of-${category}`;

const types: TypeCounts[] = [
  {
    type: 'Bug',
    total: 8,
    categories: [
      { category: 'Proposed', count: 3 },
      { category: 'Completed', count: 5 },
    ],
    states: [],
  },
  {
    type: 'Change Request',
    total: 20,
    categories: [
      { category: 'InProgress', count: 12 },
      { category: 'Completed', count: 7 },
      { category: 'OnHold', count: 1 },
    ],
    states: [],
  },
];

type Series = {
  name: string;
  type: string;
  stack: string;
  data: number[];
  itemStyle: { color: string; borderColor: string; borderWidth: number };
};
type Options = {
  series: Series[];
  yAxis: { type: string; data: string[] };
  xAxis: unknown;
  tooltip: { renderMode: string };
};

function build() {
  return typeChartOptions(types, colorOf, '#ffffff') as unknown as Options;
}

describe('typeChartOptions', () => {
  it('stacks one bar per type, largest type first, by category in workflow order then any other', () => {
    const options = build();

    // Horizontal bars read top to bottom, so the axis lists the largest type last.
    expect(options.yAxis).toMatchObject({ type: 'category', data: ['Bug', 'Change Request'] });
    expect(options.series.map((series) => series.name)).toEqual([
      'Proposed',
      'In progress',
      'Completed',
      'OnHold',
    ]);
    expect(options.series.every((series) => series.type === 'bar' && series.stack === 'total')).toBe(true);
  });

  it('gives each category its color and a zero where a type has none of it', () => {
    const [proposed, inProgress, , onHold] = build().series;

    expect(proposed?.data).toEqual([3, 0]);
    expect(inProgress?.data).toEqual([0, 12]);
    expect(onHold?.data).toEqual([0, 1]);
    expect(proposed?.itemStyle).toMatchObject({
      color: 'color-of-Proposed',
      borderColor: '#ffffff',
      borderWidth: 2,
    });
  });

  it('draws its tooltip inside the chart, not as injected HTML', () => {
    expect(build().tooltip.renderMode).toBe('richText');
  });
});
