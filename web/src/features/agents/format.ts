/** How long ago an ISO time was, short: "45 s", "12 min", "2 h", "3 d". Future times count as now. */
export function durationSince(iso: string, now: number = Date.now()): string {
  const seconds = Math.max(0, Math.floor((now - new Date(iso).getTime()) / 1000));
  if (seconds < 60) {
    return `${String(seconds)} s`;
  }
  if (seconds < 3600) {
    return `${String(Math.floor(seconds / 60))} min`;
  }
  if (seconds < 48 * 3600) {
    return `${String(Math.floor(seconds / 3600))} h`;
  }
  return `${String(Math.floor(seconds / 86_400))} d`;
}

/** "succeeded" as "Succeeded", "succeededWithIssues" as "Succeeded with issues". */
export function humanize(value: string): string {
  const words = value.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase();
  return words.charAt(0).toUpperCase() + words.slice(1);
}
