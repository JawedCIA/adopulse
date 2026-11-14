import { Button } from '@/components/ui/button';

/** Last-resort error page for a failure in the shell itself, where no layout is available. */
export function RootError() {
  return (
    <main className="mx-auto flex min-h-dvh max-w-md flex-col items-start justify-center gap-4 px-6">
      <h1 className="text-xl font-semibold">AdoPulse could not start</h1>
      <p className="text-sm text-muted-foreground">Something went wrong while loading the app.</p>
      <Button
        onClick={() => {
          window.location.reload();
        }}
      >
        Reload
      </Button>
    </main>
  );
}
