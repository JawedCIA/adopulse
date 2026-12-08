import type { AgentOsFamily, PooledAgent } from '@/features/ops/api';

// Agents by operating system family (F-098), for the wall and the Agents page.

const families: { os: AgentOsFamily; name: string }[] = [
  { os: 'windows', name: 'Windows' },
  { os: 'linux', name: 'Linux' },
  { os: 'macos', name: 'macOS' },
  { os: 'other', name: 'Other' },
];

export type OsCount = { os: AgentOsFamily; name: string; count: number };

/** A family's name as shown, for example "macOS". */
export function osName(os: AgentOsFamily): string {
  return families.find((family) => family.os === os)?.name ?? 'Other';
}

/** How many agents run each family, in a fixed order, leaving out families with none; they add up to the total. */
export function osCounts(agents: PooledAgent[]): OsCount[] {
  return families
    .map((family) => ({ ...family, count: agents.filter((agent) => agent.os === family.os).length }))
    .filter((family) => family.count > 0);
}

/** The counts on one line, for example "Windows 120 · Linux 38 · macOS 5"; empty without agents. */
export function osLine(agents: PooledAgent[]): string {
  return osCounts(agents)
    .map((family) => `${family.name} ${String(family.count)}`)
    .join(' · ');
}
