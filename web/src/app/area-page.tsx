import { EmptyState } from '@/components/empty-state';

import type { Area } from './areas';
import { PageHeader } from './page-header';

/** The empty page for an area whose feature has not been built yet. */
export function AreaPage({ area }: { area: Area }) {
  return (
    <div className="mx-auto max-w-5xl">
      <PageHeader title={area.title} summary={area.summary} />
      <EmptyState icon={area.icon} title="No Azure DevOps connection yet">
        <p>{area.emptyDescription}</p>
      </EmptyState>
    </div>
  );
}
