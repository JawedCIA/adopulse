import type { ChartOptions } from '@/lib/charts';

export type CapacityColors = {
  busy: string;
  idle: string;
  offline: string;
  disabled: string;
  surface: string;
};

export type Capacity = { busy: number; idle: number; offline: number; disabled: number; total: number };

export type CapacityState = 'busy' | 'idle' | 'offline' | 'disabled';

/** Each agent has exactly one state, first match wins: disabled, offline, busy, otherwise idle. */
export function capacityState(agent: { enabled: boolean; status: string; busy: boolean }): CapacityState {
  if (!agent.enabled) {
    return 'disabled';
  }
  if (agent.status !== 'online') {
    return 'offline';
  }
  return agent.busy ? 'busy' : 'idle';
}

/** How many agents are in each state; the four always add up to the total. */
export function capacityStates(agents: { enabled: boolean; status: string; busy: boolean }[]): Capacity {
  const capacity: Capacity = { busy: 0, idle: 0, offline: 0, disabled: 0, total: agents.length };
  for (const agent of agents) {
    capacity[capacityState(agent)] += 1;
  }
  return capacity;
}

/** The states in ring order: offline and busy, the two closest colors, never touch. */
export const capacityOrder = [
  { key: 'busy', name: 'Busy' },
  { key: 'idle', name: 'Idle' },
  { key: 'offline', name: 'Offline' },
  { key: 'disabled', name: 'Disabled' },
] as const;

/** The capacity donut (F-036): one slice per state that has agents, separated by gaps. */
export function capacityOptions(capacity: Capacity, colors: CapacityColors): ChartOptions {
  return {
    animation: false,
    tooltip: {
      trigger: 'item',
      // Drawn inside the chart: no HTML is injected into the page (the CSP allows no inline styles).
      renderMode: 'richText',
      backgroundColor: colors.surface,
      formatter: '{b}: {c} ({d}%)',
    },
    series: [
      {
        type: 'pie',
        radius: ['62%', '86%'],
        padAngle: 1,
        avoidLabelOverlap: false,
        label: { show: false },
        labelLine: { show: false },
        itemStyle: { borderColor: colors.surface, borderWidth: 2, borderRadius: 4 },
        data: capacityOrder
          .filter((state) => capacity[state.key] > 0)
          .map((state) => ({
            name: state.name,
            value: capacity[state.key],
            itemStyle: { color: colors[state.key] },
          })),
      },
    ],
  };
}
