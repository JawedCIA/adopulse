import { Compass } from 'lucide-react';
import { Link } from 'react-router';

import { EmptyState } from '@/components/empty-state';
import { Button } from '@/components/ui/button';

import { PageHeader } from './page-header';

export function NotFoundPage() {
  return (
    <div className="mx-auto max-w-5xl">
      <PageHeader title="Page not found" />
      <EmptyState icon={Compass} title="There is nothing at this address">
        <p>The link may be out of date, or the page may have moved.</p>
        <Button asChild variant="outline" className="mt-6">
          <Link to="/">Go to Overview</Link>
        </Button>
      </EmptyState>
    </div>
  );
}
