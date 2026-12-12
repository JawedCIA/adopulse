import { FlaskConical } from 'lucide-react';

import { useCurrentUser } from '@/features/auth/current-user';

/**
 * F-075: in the Docker demo (Demo:Enabled), every page says the data is simulated, so nobody mistakes it for a real
 * server. Nothing shows while the user is loading or cannot be read: the app's own states cover those.
 */
export function DemoBand() {
  const user = useCurrentUser();
  if (user.data?.demo !== true) {
    return null;
  }

  return (
    <aside
      aria-label="Demo notice"
      className="relative z-20 flex items-center justify-center gap-2 border-b border-warning/50 bg-warning/10 px-6 py-1.5 text-sm"
    >
      <FlaskConical aria-hidden="true" className="size-4 shrink-0 text-warning" />
      <span>Demo: the data comes from a simulated Azure DevOps Server, not a real one.</span>
    </aside>
  );
}
