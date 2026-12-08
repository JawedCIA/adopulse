import { describe, expect, it } from 'vitest';

import type { PooledAgent } from '@/features/ops/api';
import { agent } from '@/test/msw';

import {
  columnsFor,
  fitPools,
  growScale,
  hiddenNote,
  maxGrowth,
  offlineLine,
  poolRows,
  rowSizes,
  rowWidthEm,
  countsEm,
  countsText,
} from './pool-rows';

function pooled(pool: string, index: number, overrides: Partial<PooledAgent> = {}): PooledAgent {
  return {
    ...agent({ id: index, name: `${pool}-agent-${String(index)}` }),
    poolId: pool.length,
    poolName: pool,
    ...overrides,
  };
}

/** `count` pools of 8 agents; with `offline`, every pool has two offline agents. */
function fleet(count: number, offline = false): PooledAgent[] {
  return Array.from({ length: count }, (_, p) =>
    Array.from({ length: 8 }, (_, a) =>
      pooled(`pool-${String(p).padStart(2, '0')}`, p * 100 + a, {
        busy: a < p % 8,
        ...(offline && a >= 6 ? { status: 'offline' } : {}),
      }),
    ),
  ).flat();
}

describe('pool rows', () => {
  it('puts the pools with offline agents first, then the busiest share, then by name', () => {
    const rows = poolRows([
      pooled('Quiet', 1),
      pooled('Busy', 2, { busy: true }),
      pooled('Busy', 3),
      pooled('Broken', 4, { status: 'offline' }),
      pooled('Broken', 5),
      pooled('Full', 6, { busy: true }),
      pooled('Also quiet', 7),
    ]);

    expect(rows.map((row) => row.name)).toEqual(['Broken', 'Full', 'Busy', 'Also quiet', 'Quiet']);
  });

  it('names the offline agents of each pool, but not the disabled ones', () => {
    const [broken] = poolRows([
      pooled('Broken', 1, { status: 'offline', name: 'zeta' }),
      pooled('Broken', 2, { status: 'offline', name: 'alpha' }),
      pooled('Broken', 3, { enabled: false, name: 'off-on-purpose' }),
    ]);

    expect(broken?.offline).toEqual(['alpha', 'zeta']);
    expect(broken?.capacity).toEqual({ busy: 0, idle: 0, offline: 2, disabled: 1, total: 3 });
  });

  it('goes into two columns past 10 pools', () => {
    expect(columnsFor(10)).toBe(1);
    expect(columnsFor(11)).toBe(2);
  });
});

describe('fitting the pools on the wall', () => {
  const screens = [
    { name: '1920×1080', height: 1080 },
    { name: '1280×720', height: 720 },
  ];
  const cases = screens.flatMap((screen) =>
    [1, 5, 20, 25, 40].flatMap((pools) => [false, true].map((offline) => ({ ...screen, pools, offline }))),
  );

  // The main wall's Agents panel is a little over half the screen's height; F-097's chart takes a third of it.
  function expectHonestFit(
    rows: ReturnType<typeof poolRows>,
    panel: number,
    sizes: ReturnType<typeof rowSizes>,
  ) {
    const fit = fitPools(rows, panel, columnsFor(rows.length), sizes);
    const drawn = fit.columns.flat();
    expect(drawn.length + fit.hidden.pools).toBe(rows.length);
    const agents = rows.reduce((sum, row) => sum + row.capacity.total, 0);
    expect(drawn.reduce((sum, row) => sum + row.capacity.total, 0) + fit.hidden.agents).toBe(agents);
    // The drawn rows are the most pressured ones, in order down each column.
    expect(drawn).toEqual(rows.slice(0, drawn.length));
    for (const column of fit.columns) {
      const used = column.reduce(
        (sum, row, index) =>
          sum +
          sizes.poolPx +
          (row.offline.length > 0 ? sizes.offlinePx : 0) +
          (index === 0 ? 0 : sizes.gapPx),
        0,
      );
      const note = fit.hidden.pools > 0 && column === fit.columns.at(-1) ? sizes.notePx + sizes.gapPx : 0;
      expect(used + note).toBeLessThanOrEqual(panel);
    }
    return fit;
  }

  it.each(cases)(
    '$pools pools at $name (offline agents: $offline): drawn plus the note always add up',
    ({ height, pools, offline }) => {
      const rows = poolRows(fleet(pools, offline));
      const sizes = rowSizes(height);
      const panel = Math.floor(height * 0.55);

      const whole = expectHonestFit(rows, panel, sizes);
      const withChart = expectHonestFit(rows, Math.floor((panel * 2) / 3), sizes);

      // Every pool fits on its own; only when each of 25 pools also has a line of offline names does one go to the note.
      if (pools <= 20 || (pools === 25 && !offline)) {
        expect(whole.hidden.pools).toBe(0);
      }
      // About 20 pools still fit with the response-time chart below them.
      if (pools <= 20 && !offline) {
        expect(withChart.hidden.pools).toBe(0);
      }
      if (pools === 40) {
        expect(withChart.hidden.pools).toBeGreaterThan(0);
      }
    },
  );

  it('shares the rows evenly between the two columns past 10 pools', () => {
    const rows = poolRows(fleet(20));
    const fit = fitPools(rows, 594, 2, rowSizes(1080));

    expect(fit.columns.map((column) => column.length)).toEqual([10, 10]);
  });

  it('shows only the note when not even one pool fits', () => {
    const rows = poolRows(fleet(3));
    const sizes = rowSizes(1080);

    const fit = fitPools(rows, sizes.notePx, 1, sizes);

    expect(fit.columns.flat()).toEqual([]);
    expect(fit.hidden).toEqual({ pools: 3, agents: 24 });
  });

  it('says how many pools and agents are not drawn', () => {
    expect(hiddenNote({ pools: 3, agents: 41 })).toBe('and 3 more pools, 41 agents, on the Agents page');
    expect(hiddenNote({ pools: 1, agents: 1 })).toBe('and 1 more pool, 1 agent, on the Agents page');
  });
});

describe('the offline names line', () => {
  it('lists every name when they fit', () => {
    expect(offlineLine(['build-01', 'build-02'], 60)).toBe('Offline: build-01, build-02');
  });

  it('lists as many as fit, then how many more', () => {
    const names = Array.from({ length: 12 }, (_, i) => `build-agent-${String(i).padStart(2, '0')}`);

    const line = offlineLine(names, 50);

    expect(line.length).toBeLessThanOrEqual(50);
    expect(line).toBe('Offline: build-agent-00, build-agent-01 +10 more');
  });

  it('keeps the first name and the count when even one name is too long', () => {
    expect(offlineLine(['a'.repeat(80), 'b'], 30)).toBe(`Offline: ${'a'.repeat(80)} +1 more`);
  });
});

describe('the pool rows above the response-time chart (F-097)', () => {
  // The chart takes the bottom third of the Agents panel; the rows keep the top two thirds, and grow only there.
  const sizes = [
    { name: '1920×1080', viewport: 1080, panel: { width: 1090, height: 520 } },
    { name: '1280×720', viewport: 720, panel: { width: 720, height: 340 } },
  ];
  const cases = sizes.flatMap((size) => [5, 20, 40].map((pools) => ({ ...size, pools })));

  it.each(cases)(
    '$pools pools at $name fit above the chart, or the note counts the rest',
    ({ viewport, panel, pools }) => {
      const rows = poolRows(fleet(pools));
      const area = { width: panel.width, height: Math.floor((panel.height * 2) / 3) };
      const scale = growScale(rows, area, viewport);
      const sizes = rowSizes(viewport, scale);

      const fit = fitPools(rows, area.height, columnsFor(pools), sizes);

      const drawn = fit.columns.flat();
      expect(drawn.length + fit.hidden.pools).toBe(pools);
      for (const column of fit.columns) {
        const used = column.reduce(
          (sum, _, index) => sum + sizes.poolPx + (index === 0 ? 0 : sizes.gapPx),
          0,
        );
        const note = fit.hidden.pools > 0 && column === fit.columns.at(-1) ? sizes.notePx + sizes.gapPx : 0;
        expect(used + note).toBeLessThanOrEqual(area.height);
      }
      if (pools <= 20) {
        expect(fit.hidden.pools).toBe(0);
      } else {
        expect(fit.hidden.pools).toBeGreaterThan(0);
      }
    },
  );
});

describe('rows that grow to fill the space', () => {
  // The main wall's Agents panel at 1920×1080: about 1,090 px wide and 520 px high.
  const panel = { width: 1090, height: 520 };

  it('gives a few pools the largest rows', () => {
    expect(growScale(poolRows(fleet(5)), panel, 1080)).toBe(maxGrowth);
  });

  it('gives more pools smaller rows, down to the smallest size', () => {
    const five = growScale(poolRows(fleet(5)), panel, 1080);
    const fifteen = growScale(poolRows(fleet(15)), panel, 1080);
    const forty = growScale(poolRows(fleet(40)), panel, 1080);

    expect(fifteen).toBeLessThan(five);
    expect(forty).toBeLessThanOrEqual(fifteen);
    expect(forty).toBe(1);
  });

  it.each([1, 5, 12, 20, 25])('never hides a pool by growing: %i pools', (pools) => {
    const rows = poolRows(fleet(pools, true));
    const scale = growScale(rows, panel, 1080);
    const smallest = fitPools(rows, panel.height, columnsFor(pools), rowSizes(1080)).hidden.pools;

    expect(fitPools(rows, panel.height, columnsFor(pools), rowSizes(1080, scale)).hidden.pools).toBe(
      smallest,
    );
  });

  it('keeps a row within its column: a narrow panel stops the growth', () => {
    const narrow = { width: 700, height: 2000 };
    const scale = growScale(poolRows(fleet(3)), narrow, 1080);

    expect(scale).toBeGreaterThan(1);
    expect(scale).toBeLessThan(maxGrowth);
    expect(rowSizes(1080, scale).fontPx * rowWidthEm(poolRows(fleet(3)))).toBeLessThanOrEqual(narrow.width);
    // Too narrow even for the smallest rows: no growth at all.
    expect(growScale(poolRows(fleet(3)), { width: 400, height: 2000 }, 1080)).toBe(1);
  });

  it('grows from the agents scene size too', () => {
    const scene = { width: 1850, height: 830 };

    expect(growScale(poolRows(fleet(5)), scene, 1080, 1.5)).toBeGreaterThan(1.5);
  });
});

describe('the counts column', () => {
  it('words the counts, leaving out zeros of offline and disabled', () => {
    expect(countsText({ total: 20, busy: 7, idle: 11, offline: 1, disabled: 1 })).toBe(
      '20 · 7 busy · 11 idle · 1 offline · 1 disabled',
    );
    expect(countsText({ total: 8, busy: 5, idle: 3, offline: 0, disabled: 0 })).toBe('8 · 5 busy · 3 idle');
  });

  it('is as wide as the longest counts of any pool, so they never wrap', () => {
    const rows = poolRows([
      ...fleet(1),
      pooled('Mixed', 900, { status: 'offline' }),
      pooled('Mixed', 901, { enabled: false }),
      pooled('Mixed', 902, { busy: true }),
    ]);
    const longest = Math.max(...rows.map((row) => countsText(row.capacity).length));

    expect(countsEm(rows)).toBeGreaterThanOrEqual(longest * 0.56);
    expect(rowWidthEm(rows)).toBeGreaterThan(countsEm(rows));
  });
});
