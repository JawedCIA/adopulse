import { useCallback, useEffect, useState } from 'react';

/** The wall's focus scenes (F-087, Platform from F-097), in their default order; the main screen is always shown between them. */
export const focusScenes = ['agents', 'pipelines', 'deployments', 'platform'] as const;
export type FocusScene = (typeof focusScenes)[number];
export type SceneId = 'main' | FocusScene;

export const sceneNames: Record<SceneId, string> = {
  main: 'Main screen',
  agents: 'Agent fleet',
  pipelines: 'Pipelines',
  deployments: 'Deployments',
  platform: 'Platform',
};

const minSeconds = 15;
const maxSeconds = 300;

/**
 * Reads the rotation from the wall's address: `rotate` in whole seconds (15 to 300, anything else leaves rotation
 * off) and `scenes`, a comma-separated list kept in its order; unknown names are ignored, and a list naming no known
 * scene shows them all.
 */
export function rotationOf(search: URLSearchParams): { seconds: number | null; scenes: FocusScene[] } {
  const rotate = search.get('rotate') ?? '';
  const value = /^\d{1,3}$/.test(rotate) ? Number(rotate) : NaN;
  const seconds = value >= minSeconds && value <= maxSeconds ? value : null;
  const named = (search.get('scenes') ?? '')
    .split(',')
    .map((name) => name.trim())
    .filter((name): name is FocusScene => (focusScenes as readonly string[]).includes(name));
  const scenes = [...new Set(named)];
  return { seconds, scenes: scenes.length === 0 ? [...focusScenes] : scenes };
}

/** The scenes to rotate through: the main screen first, then each chosen scene that has something to show. */
export function playlist(scenes: FocusScene[], hasContent: Record<FocusScene, boolean>): SceneId[] {
  return ['main', ...scenes.filter((scene) => hasContent[scene])];
}

/** The scene after `current`; a scene no longer in the list goes back to the main screen. */
export function nextScene(list: SceneId[], current: SceneId): SceneId {
  const at = list.indexOf(current);
  return at === -1 ? 'main' : (list[(at + 1) % list.length] ?? 'main');
}

type RotationState = { scene: SceneId; endsAt: number; left: number | null };

/**
 * Moves through `list` every `seconds` (null: stays on the main screen). Pausing keeps the time that was left, and a
 * scene that empties out shows the main screen until the next change.
 */
export function useRotation(seconds: number | null, list: SceneId[]) {
  const span = (seconds ?? 0) * 1000;
  const [state, setState] = useState<RotationState>(() => ({
    scene: 'main',
    endsAt: Date.now() + span,
    left: null,
  }));
  const scene = seconds !== null && list.includes(state.scene) ? state.scene : 'main';
  const key = list.join(',');

  useEffect(() => {
    if (seconds === null || state.left !== null) {
      return;
    }
    const timer = window.setTimeout(
      () => {
        setState({
          scene: nextScene(key.split(',') as SceneId[], scene),
          endsAt: Date.now() + span,
          left: null,
        });
      },
      Math.max(0, state.endsAt - Date.now()),
    );
    return () => {
      window.clearTimeout(timer);
    };
  }, [seconds, span, key, scene, state.endsAt, state.left]);

  const toggle = useCallback(() => {
    setState((current) =>
      current.left === null
        ? { ...current, left: Math.max(0, current.endsAt - Date.now()) }
        : { ...current, endsAt: Date.now() + current.left, left: null },
    );
  }, []);

  return { scene, paused: state.left !== null, endsAt: state.endsAt, left: state.left, toggle };
}
