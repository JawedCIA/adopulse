import type { ReactNode } from 'react';

import { useTheme } from '@/app/theme-provider';
import { AmbientLight } from '@/components/ambient-light';
import { GlassCard } from '@/components/ui/glass-card';

type AuthScreenProps = {
  title: string;
  summary: string;
  children: ReactNode;
};

/** A full-page card for sign-in and the forced password change, shown instead of the app shell. */
export function AuthScreen({ title, summary, children }: AuthScreenProps) {
  const { resolvedTheme } = useTheme();

  return (
    <div className="relative flex min-h-dvh items-center justify-center bg-background px-4 py-10 text-foreground">
      <AmbientLight />
      <main className="relative z-10 w-full max-w-md">
        <img
          src={`/brand/adopulse-logo-${resolvedTheme}.svg`}
          alt="AdoPulse"
          width={176}
          height={43}
          className="mx-auto mb-8"
        />
        <GlassCard>
          <div className="flex flex-col gap-6 p-8">
            <div>
              <h1 className="text-2xl font-semibold">{title}</h1>
              <p className="mt-2 text-sm text-muted-foreground">{summary}</p>
            </div>
            {children}
          </div>
        </GlassCard>
      </main>
    </div>
  );
}
