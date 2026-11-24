import { act, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import axe from 'axe-core';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { HelpTip } from './help-tip';

function renderTip() {
  render(
    <div>
      <h2>
        p95 wait <HelpTip name="p95 wait">95% of jobs waited this long or less.</HelpTip>
      </h2>
      <button type="button">Elsewhere</button>
    </div>,
  );
  return screen.getByRole('button', { name: 'About p95 wait' });
}

const tipShown = () => screen.queryByRole('tooltip');

describe('help tip (F-071)', () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it('is an "About <name>" button that points to its text, read by screen readers', () => {
    const button = renderTip();

    const tip = screen.getByRole('tooltip', { hidden: true });
    expect(button).toHaveAttribute('aria-describedby', tip.id);
    expect(button).toHaveAccessibleDescription('95% of jobs waited this long or less.');
    expect(tipShown()).toBeNull();
  });

  it('renders its tip outside any card, beside its button, so a glass card cannot move it', () => {
    render(
      <div className="backdrop-blur-xl" data-testid="card">
        Agents <HelpTip name="Agents">Agents running a job.</HelpTip>
      </div>,
    );
    const button = screen.getByRole('button', { name: 'About Agents' });
    button.getBoundingClientRect = () => ({
      top: 100,
      bottom: 120,
      left: 300,
      right: 320,
      width: 20,
      height: 20,
      x: 300,
      y: 100,
      toJSON: () => ({}),
    });

    fireEvent.mouseEnter(button);

    const tip = screen.getByRole('tooltip');
    expect(screen.getByTestId('card')).not.toContainElement(tip);
    expect(tip.parentElement).toBe(document.body);
    expect(tip).toHaveClass('fixed');
    expect(tip.style.top).toBe('126px');
    expect(tip.style.left).toBe('288px');
  });

  it('opens on hover, stays open while the pointer moves onto the tip, and closes when it moves away', () => {
    vi.useFakeTimers();
    const button = renderTip();

    fireEvent.mouseEnter(button);
    expect(tipShown()).toHaveTextContent('95% of jobs waited this long or less.');
    fireEvent.mouseLeave(button);
    fireEvent.mouseEnter(screen.getByRole('tooltip'));
    act(() => {
      vi.advanceTimersByTime(500);
    });
    expect(tipShown()).not.toBeNull();

    fireEvent.mouseLeave(screen.getByRole('tooltip'));
    act(() => {
      vi.advanceTimersByTime(500);
    });
    expect(tipShown()).toBeNull();
  });

  it('opens on keyboard focus, closes with Escape, and closes when focus moves on', async () => {
    const user = userEvent.setup();
    renderTip();

    await user.tab();
    expect(tipShown()).not.toBeNull();
    await user.keyboard('{Escape}');
    expect(tipShown()).toBeNull();
    await user.tab();
    expect(screen.getByRole('button', { name: 'Elsewhere' })).toHaveFocus();
    expect(tipShown()).toBeNull();

    await user.tab({ shift: true });
    expect(tipShown()).not.toBeNull();
    await user.tab();
    expect(tipShown()).toBeNull();
  });

  it('opens on tap, closes on a second tap or a tap elsewhere', () => {
    const button = renderTip();

    fireEvent.click(button);
    expect(tipShown()).not.toBeNull();
    fireEvent.click(button);
    expect(tipShown()).toBeNull();

    fireEvent.click(button);
    expect(tipShown()).not.toBeNull();
    fireEvent.pointerDown(screen.getByRole('button', { name: 'Elsewhere' }));
    expect(tipShown()).toBeNull();
  });

  it('never follows a link it sits in', () => {
    const followed = vi.fn();
    render(
      <a
        href="/agents"
        onClick={(event) => {
          event.preventDefault();
          followed();
        }}
      >
        Agents <HelpTip name="Agents">Agents running a job.</HelpTip>
      </a>,
    );

    fireEvent.click(screen.getByRole('button', { name: 'About Agents' }));

    expect(followed).not.toHaveBeenCalled();
    expect(tipShown()).not.toBeNull();
  });

  it('does not animate, so reduced motion needs nothing extra', () => {
    const button = renderTip();
    fireEvent.mouseEnter(button);

    expect(screen.getByRole('tooltip').getAttribute('class')).not.toMatch(/animate-/);
  });

  it.each(['light', 'dark'])(
    'has no serious accessibility violations while open in the %s theme',
    async (theme) => {
      document.documentElement.classList.toggle('dark', theme === 'dark');
      const button = renderTip();
      fireEvent.mouseEnter(button);

      const results = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } });
      expect(results.violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')).toEqual([]);
      document.documentElement.classList.remove('dark');
    },
  );
});
