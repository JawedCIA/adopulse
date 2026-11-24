import { act, render, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { renderApp } from '@/test/render-app';

import { HeaderClock } from './header-clock';

const format = (date: Date) =>
  new Intl.DateTimeFormat(undefined, {
    weekday: 'short',
    day: 'numeric',
    month: 'short',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
  }).format(date);

describe('header clock (F-034)', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'Date'] });
    vi.setSystemTime(new Date('2026-11-24T09:14:50Z'));
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  it('shows the date and time in the viewer’s time zone and moves on each minute', () => {
    render(<HeaderClock />);

    const clock = screen.getByText(format(new Date('2026-11-24T09:14:50Z')));
    expect(clock.tagName).toBe('TIME');
    act(() => {
      vi.advanceTimersByTime(9_000);
    });
    expect(clock).toHaveTextContent(format(new Date('2026-11-24T09:14:00Z')));
    act(() => {
      vi.advanceTimersByTime(1_000);
    });
    expect(clock).toHaveTextContent(format(new Date('2026-11-24T09:15:00Z')));
    expect(clock).toHaveAttribute('dateTime', '2026-11-24T09:15:00.000Z');
  });

  it('sits at the header’s left, before the controls', () => {
    vi.useRealTimers();
    renderApp('/settings');

    const header = document.querySelector('header');
    if (header === null) {
      throw new Error('no header');
    }
    expect(header.firstElementChild?.tagName).toBe('TIME');
    expect(within(header).getByRole('group', { name: 'Theme' })).toBeInTheDocument();
  });
});
