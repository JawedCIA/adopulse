/** A wait, short: "42 s", "1 min 30 s" (under 10 minutes), "25 min", "1 h 25 min". */
export function formatWait(seconds: number): string {
  const total = Math.max(0, Math.round(seconds));
  if (total < 60) {
    return `${String(total)} s`;
  }
  const minutes = Math.floor(total / 60);
  const rest = total % 60;
  if (total < 600) {
    return rest === 0 ? `${String(minutes)} min` : `${String(minutes)} min ${String(rest)} s`;
  }
  if (total < 3600) {
    return `${String(Math.round(total / 60))} min`;
  }
  const roundedMinutes = Math.round(total / 60);
  const hours = Math.floor(roundedMinutes / 60);
  const leftover = roundedMinutes % 60;
  return leftover === 0 ? `${String(hours)} h` : `${String(hours)} h ${String(leftover)} min`;
}
