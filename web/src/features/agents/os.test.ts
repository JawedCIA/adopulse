import { describe, expect, it } from 'vitest';

import type { PooledAgent } from '@/features/ops/api';
import { agent } from '@/test/msw';

import { osCounts, osLine, osName } from './os';

function pooled(os: PooledAgent['os'], id: number): PooledAgent {
  return { ...agent({ id, os }), poolId: 1, poolName: 'Mixed' };
}

function fleet(windows: number, linux: number, macos: number, other: number): PooledAgent[] {
  let id = 0;
  const make = (os: PooledAgent['os'], count: number) =>
    Array.from({ length: count }, () => pooled(os, (id += 1)));
  return [
    ...make('linux', linux),
    ...make('other', other),
    ...make('windows', windows),
    ...make('macos', macos),
  ];
}

describe('agents by operating system (F-098)', () => {
  it('counts each family in a fixed order: Windows, Linux, macOS, Other', () => {
    expect(osCounts(fleet(120, 38, 5, 2))).toEqual([
      { os: 'windows', name: 'Windows', count: 120 },
      { os: 'linux', name: 'Linux', count: 38 },
      { os: 'macos', name: 'macOS', count: 5 },
      { os: 'other', name: 'Other', count: 2 },
    ]);
  });

  it('leaves out families with no agents', () => {
    expect(osCounts(fleet(3, 0, 1, 0)).map((family) => family.os)).toEqual(['windows', 'macos']);
  });

  it('adds up to the agent total', () => {
    const agents = fleet(7, 4, 0, 3);

    expect(osCounts(agents).reduce((total, family) => total + family.count, 0)).toBe(agents.length);
  });

  it('words the counts on one line', () => {
    expect(osLine(fleet(120, 38, 5, 0))).toBe('Windows 120 · Linux 38 · macOS 5');
    expect(osLine(fleet(0, 0, 0, 4))).toBe('Other 4');
    expect(osLine([])).toBe('');
  });

  it('names each family', () => {
    expect(['windows', 'linux', 'macos', 'other'].map((os) => osName(os as PooledAgent['os']))).toEqual([
      'Windows',
      'Linux',
      'macOS',
      'Other',
    ]);
  });
});
