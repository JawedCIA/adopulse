import { TriangleAlert } from 'lucide-react';
import { Component, type ReactNode } from 'react';

import { Button } from '@/components/ui/button';
import { GlassCard } from '@/components/ui/glass-card';

type PageErrorBoundaryProps = { children: ReactNode };
type PageErrorBoundaryState = { failed: boolean };

/**
 * Keeps one broken page from blanking the whole app: the shell stays usable and the page
 * offers a retry. The layout keys this by path, so navigating away also clears the error.
 * Error details are not shown to users (docs/SECURITY.md); React reports them to the console.
 */
export class PageErrorBoundary extends Component<PageErrorBoundaryProps, PageErrorBoundaryState> {
  override state: PageErrorBoundaryState = { failed: false };

  static getDerivedStateFromError(): PageErrorBoundaryState {
    return { failed: true };
  }

  private readonly retry = () => {
    this.setState({ failed: false });
  };

  override render() {
    if (!this.state.failed) {
      return this.props.children;
    }

    return (
      <div className="mx-auto max-w-5xl">
        <GlassCard>
          <div role="alert" className="flex flex-col items-start p-8">
            <span className="mb-4 flex size-12 items-center justify-center rounded-full border border-warning/50 text-warning">
              <TriangleAlert aria-hidden="true" className="size-6" />
            </span>
            <h1 className="text-2xl font-semibold tracking-tight">This page could not be displayed</h1>
            <p className="mt-2 text-base text-muted-foreground">
              Something went wrong while showing this page. The rest of AdoPulse still works.
            </p>
            <Button className="mt-6" onClick={this.retry}>
              Try again
            </Button>
          </div>
        </GlassCard>
      </div>
    );
  }
}
