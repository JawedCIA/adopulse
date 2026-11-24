import { act, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { FreshnessNote, oldestAsOf, UpdatedAgo, worstWarning } from './freshness';

const now = new Date('2026-11-24T09:00:30Z');

describe('freshness (F-034)', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'setInterval', 'clearInterval', 'Date'] });
    vi.setSystemTime(now);
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it('says how long ago the data was collected and ticks each second without refetching', () => {
    const fetchSpy = vi.spyOn(globalThis, 'fetch');
    render(<UpdatedAgo asOf="2026-11-24T09:00:18Z" warning={null} />);

    expect(screen.getByText(/Updated/)).toHaveTextContent('Updated 12 s ago');
    act(() => {
      vi.advanceTimersByTime(1000);
    });
    expect(screen.getByText(/Updated/)).toHaveTextContent('Updated 13 s ago');
    act(() => {
      vi.advanceTimersByTime(5000);
    });
    expect(screen.getByText(/Updated/)).toHaveTextContent('Updated 18 s ago');
    expect(fetchSpy).not.toHaveBeenCalled();
    fetchSpy.mockRestore();
  });

  it.each([
    ['late', 'collection is late'],
    ['failing', 'collection is failing'],
  ] as const)('turns to a warning with an icon and words when the collector is %s', (warning, words) => {
    const { container } = render(<UpdatedAgo asOf="2026-11-24T08:50:00Z" warning={warning} />);

    const note = container.querySelector('[data-freshness]');
    expect(note).toHaveAttribute('data-freshness', warning);
    expect(note).toHaveTextContent(`Updated 10 min ago · ${words}`);
    expect(note).toHaveClass('text-warning');
    expect(note?.querySelector('svg')).not.toBeNull();
  });

  it('is plain and muted when collection is fine', () => {
    const { container } = render(<UpdatedAgo asOf="2026-11-24T09:00:00Z" warning={null} />);

    const note = container.querySelector('[data-freshness]');
    expect(note).toHaveAttribute('data-freshness', 'ok');
    expect(note).toHaveClass('text-muted-foreground');
    expect(note).not.toHaveTextContent('collection is');
  });

  it('uses the oldest collection and the worst collector state for a page', () => {
    const { container } = render(
      <FreshnessNote
        freshness={[
          { collection: 'A', asOf: '2026-11-24T09:00:20Z', collectorState: 'ok' },
          { collection: 'B', asOf: '2026-11-24T08:59:30Z', collectorState: 'late' },
          { collection: 'C', asOf: null, collectorState: 'never' },
        ]}
      />,
    );

    expect(container).toHaveTextContent('Updated 1 min ago (oldest of 2 collections) · collection is late');
  });

  it('shows nothing before the first collection', () => {
    const { container } = render(
      <FreshnessNote freshness={[{ collection: 'A', asOf: null, collectorState: 'never' }]} />,
    );

    expect(container).toBeEmptyDOMElement();
  });

  it('ranks failing above late, and ignores fine states', () => {
    expect(worstWarning(['ok', 'late', 'failing'])).toBe('failing');
    expect(worstWarning(['ok', 'late', 'skipped'])).toBe('late');
    expect(worstWarning(['ok', 'never', 'skipped'])).toBeNull();
    expect(oldestAsOf([])).toBeNull();
  });
});
