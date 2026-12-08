import { render, screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';

import type { InventoryResponse } from '@/features/overview/api';

import { InventoryRibbon, ribbonItems, ribbonNumber } from './inventory-ribbon';

describe('ribbon numbers', () => {
  it.each([
    [0, '0'],
    [48, '48'],
    [99_999, '99,999'],
    [100_000, '100 k'],
    [392_417, '392 k'],
    [999_499, '999 k'],
    [1_000_000, '1 M'],
    [1_234_567, '1.2 M'],
  ])('shows %i as "%s"', (value, text) => {
    expect(ribbonNumber(value).text).toBe(text);
  });

  it('always keeps the whole number for screen readers and the tooltip', () => {
    expect(ribbonNumber(392_417).full).toBe('392,417');
    expect(ribbonNumber(48).full).toBe('48');
  });
});

function ready(value: number) {
  return { status: 'ready' as const, asOf: '2026-12-08T09:00:00Z', value, since: null };
}

function inventory(): InventoryResponse {
  return {
    connectionId: '00000000-0000-4000-8000-000000000001',
    collections: 3,
    collectionsAnswering: 3,
    activeCommitThreshold: 1,
    totals: {
      pools: ready(21),
      agentsOnline: ready(150),
      activeTeamProjects: ready(300),
      testPassRate30d: 0.97,
      teamProjects: ready(512),
      agents: ready(163),
      buildPipelines: ready(4_210),
      releasePipelines: ready(380),
      repositories: ready(2_904),
      workItems: ready(1_873_226),
      testCases: ready(392_417),
      pipelineRuns30d: ready(118_540),
      pullRequestsMerged30d: ready(9_870),
      testRuns30d: ready(64_002),
      activeUsers30d: ready(1_412),
      deployments30d: ready(7_733),
    },
    byCollection: [],
  };
}

describe('the inventory ribbon', () => {
  it('uses short labels for the 30-day figures', () => {
    expect(ribbonItems(inventory()).map((item) => item.label)).toEqual([
      'Collections',
      'Team projects',
      'Agents',
      'Pipelines',
      'Repositories',
      'Work items',
      'Test cases',
      'Runs, 30 d',
      'PRs merged, 30 d',
      'Test runs, 30 d',
      'Active users, 30 d',
      'Deployments, 30 d',
    ]);
  });

  it('shows real-size numbers short, never cut, with the whole number for screen readers', () => {
    render(<InventoryRibbon data={inventory()} />);

    const ribbon = screen.getByRole('region', { name: 'Platform inventory' });
    const figure = (label: string): HTMLElement => {
      const value = within(ribbon).getByText(label).closest('div')?.querySelector('dd');
      if (value == null) {
        throw new Error(`No figure for ${label}`);
      }
      return value;
    };
    expect(figure('Work items')).toHaveTextContent('1.9 M1,873,226');
    expect(within(figure('Work items')).getByText('1.9 M')).toHaveAttribute('aria-hidden', 'true');
    expect(within(figure('Work items')).getByText('1,873,226')).toHaveClass('sr-only');
    expect(figure('Test cases')).toHaveAttribute('title', '392,417');
    expect(figure('Runs, 30 d')).toHaveTextContent('119 k');
    expect(figure('Pipelines').textContent).toBe('4,590');
    // Numbers never wrap or get cut, and labels wrap rather than being cut off.
    for (const value of within(ribbon).getAllByRole('definition')) {
      expect(value).toHaveClass('whitespace-nowrap');
      expect(value).not.toHaveClass('truncate');
    }
    for (const term of within(ribbon).getAllByRole('term')) {
      expect(term.querySelector('.truncate')).toBeNull();
    }
  });
});
