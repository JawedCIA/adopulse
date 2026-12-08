import { act, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { nextScene, playlist, rotationOf, useRotation, type SceneId } from './rotation';

// F-087: rotation between the main screen and the focus scenes, set in the address.

const all = ['agents', 'pipelines', 'deployments', 'platform'] as const;

describe('rotation from the address', () => {
  it('is off without rotate', () => {
    expect(rotationOf(new URLSearchParams(''))).toEqual({ seconds: null, scenes: [...all] });
  });

  it.each(['15', '30', '300'])('rotates every %s seconds', (value) => {
    expect(rotationOf(new URLSearchParams({ rotate: value })).seconds).toBe(Number(value));
  });

  it.each(['14', '301', '0', '-30', 'abc', '30s', '12.5', ''])(
    'leaves rotation off for rotate=%s',
    (value) => {
      expect(rotationOf(new URLSearchParams({ rotate: value })).seconds).toBeNull();
    },
  );

  it('keeps the chosen scenes in their order, ignoring unknown ones and repeats', () => {
    const search = new URLSearchParams({ rotate: '30', scenes: 'pipelines,bogus, agents,pipelines' });
    expect(rotationOf(search).scenes).toEqual(['pipelines', 'agents']);
  });

  it.each(['', 'bogus', 'main,nothing'])('shows every scene when scenes=%s names none it knows', (value) => {
    expect(rotationOf(new URLSearchParams({ rotate: '30', scenes: value })).scenes).toEqual([...all]);
  });
});

describe('playlist', () => {
  it('starts with the main screen and skips scenes with nothing to show', () => {
    expect(
      playlist([...all], { agents: true, pipelines: false, deployments: true, platform: false }),
    ).toEqual(['main', 'agents', 'deployments']);
  });

  it('keeps the main screen when every scene is empty', () => {
    expect(
      playlist([...all], { agents: false, pipelines: false, deployments: false, platform: false }),
    ).toEqual(['main']);
  });

  it('goes round in order and back to the main screen', () => {
    const list: SceneId[] = ['main', 'agents', 'deployments'];
    expect(nextScene(list, 'main')).toBe('agents');
    expect(nextScene(list, 'agents')).toBe('deployments');
    expect(nextScene(list, 'deployments')).toBe('main');
    // A scene that just emptied out moves on to the main screen.
    expect(nextScene(list, 'pipelines')).toBe('main');
  });
});

describe('rotating over time', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  const list: SceneId[] = ['main', 'agents', 'pipelines'];

  it('changes scene when its time is up, and goes round', () => {
    const { result } = renderHook(() => useRotation(20, list));
    expect(result.current.scene).toBe('main');
    act(() => {
      vi.advanceTimersByTime(19_900);
    });
    expect(result.current.scene).toBe('main');
    act(() => {
      vi.advanceTimersByTime(200);
    });
    expect(result.current.scene).toBe('agents');
    act(() => {
      vi.advanceTimersByTime(20_000);
    });
    expect(result.current.scene).toBe('pipelines');
    act(() => {
      vi.advanceTimersByTime(20_000);
    });
    expect(result.current.scene).toBe('main');
  });

  it('stays on the main screen when rotation is off', () => {
    const { result } = renderHook(() => useRotation(null, list));
    act(() => {
      vi.advanceTimersByTime(600_000);
    });
    expect(result.current.scene).toBe('main');
  });

  it('holds the scene while paused and keeps the time that was left', () => {
    const { result } = renderHook(() => useRotation(20, list));
    act(() => {
      vi.advanceTimersByTime(15_000);
    });
    act(() => {
      result.current.toggle();
    });
    expect(result.current.paused).toBe(true);
    act(() => {
      vi.advanceTimersByTime(120_000);
    });
    expect(result.current.scene).toBe('main');
    act(() => {
      result.current.toggle();
    });
    expect(result.current.paused).toBe(false);
    act(() => {
      vi.advanceTimersByTime(4_900);
    });
    expect(result.current.scene).toBe('main');
    act(() => {
      vi.advanceTimersByTime(200);
    });
    expect(result.current.scene).toBe('agents');
  });

  it('shows the main screen when the current scene empties out', () => {
    const { result, rerender } = renderHook(({ scenes }) => useRotation(20, scenes), {
      initialProps: { scenes: list },
    });
    act(() => {
      vi.advanceTimersByTime(20_100);
    });
    expect(result.current.scene).toBe('agents');
    rerender({ scenes: ['main', 'pipelines'] });
    expect(result.current.scene).toBe('main');
  });
});
