import { describe, expect, it } from 'vitest';

import { capacityOptions, capacityStates, type CapacityColors } from './capacity-options';

const colors: CapacityColors = {
  busy: '#00876a',
  idle: '#4c58d9',
  offline: '#c2352b',
  disabled: '#858399',
  surface: '#ffffff',
};

type Slice = { name: string; value: number; itemStyle: { color: string } };
type Options = {
  series: {
    type: string;
    radius: string[];
    padAngle: number;
    itemStyle: { borderColor: string; borderWidth: number };
    data: Slice[];
  }[];
  tooltip: { renderMode: string };
};

describe('capacityStates', () => {
  it('gives each agent one state: disabled, then offline, then busy, otherwise idle', () => {
    expect(
      capacityStates([
        { enabled: true, status: 'online', busy: true },
        { enabled: true, status: 'online', busy: false },
        { enabled: true, status: 'offline', busy: false },
        // Offline wins over busy, and disabled over everything.
        { enabled: true, status: 'offline', busy: true },
        { enabled: false, status: 'online', busy: true },
        { enabled: false, status: 'offline', busy: false },
      ]),
    ).toEqual({ busy: 1, idle: 1, offline: 2, disabled: 2, total: 6 });
  });
});

describe('capacityOptions', () => {
  it('draws a ring with one slice per state in a fixed order and the theme colors', () => {
    const options = capacityOptions(
      { busy: 3, idle: 2, offline: 1, disabled: 1, total: 7 },
      colors,
    ) as unknown as Options;
    const series = options.series[0];

    expect(series?.type).toBe('pie');
    expect(series?.radius).toEqual(['62%', '86%']);
    expect(series?.data.map((slice) => [slice.name, slice.value, slice.itemStyle.color])).toEqual([
      ['Busy', 3, colors.busy],
      ['Idle', 2, colors.idle],
      // Disabled sits between offline and busy, so the two closest colors never touch.
      ['Offline', 1, colors.offline],
      ['Disabled', 1, colors.disabled],
    ]);
  });

  it('leaves out empty states, so one state alone is a full ring', () => {
    const options = capacityOptions(
      { busy: 0, idle: 5, offline: 0, disabled: 0, total: 5 },
      colors,
    ) as unknown as Options;

    expect(options.series[0]?.data.map((slice) => slice.name)).toEqual(['Idle']);
  });

  it('separates slices with a gap in the surface color and draws its tooltip inside the chart', () => {
    const options = capacityOptions(
      { busy: 1, idle: 1, offline: 0, disabled: 0, total: 2 },
      colors,
    ) as unknown as Options;

    expect(options.series[0]?.itemStyle).toMatchObject({ borderColor: colors.surface, borderWidth: 2 });
    expect(options.tooltip.renderMode).toBe('richText');
  });
});
