import type { CategoryCount, ProjectWorkItems, TypeCounts } from './api';
import { knownCategories } from './categories';

function rank(category: string): number {
  const index = (knownCategories as readonly string[]).indexOf(category);
  return index < 0 ? knownCategories.length : index;
}

/** Category totals in workflow order, then any other category by name. */
export function orderCategories(counts: CategoryCount[]): CategoryCount[] {
  return [...counts].sort(
    (a, b) => rank(a.category) - rank(b.category) || a.category.localeCompare(b.category),
  );
}

/** Each type's counts summed over the given projects (for "All projects"), largest type first. */
export function mergeTypes(projects: ProjectWorkItems[]): TypeCounts[] {
  const types = new Map<string, TypeCounts>();
  for (const type of projects.flatMap((project) => project.types)) {
    const merged = types.get(type.type) ?? { type: type.type, total: 0, categories: [], states: [] };
    merged.total += type.total;
    for (const category of type.categories) {
      const known = merged.categories.find((candidate) => candidate.category === category.category);
      if (known === undefined) {
        merged.categories.push({ ...category });
      } else {
        known.count += category.count;
      }
    }
    for (const state of type.states) {
      const known = merged.states.find(
        (candidate) => candidate.state === state.state && candidate.category === state.category,
      );
      if (known === undefined) {
        merged.states.push({ ...state });
      } else {
        known.count += state.count;
      }
    }
    types.set(type.type, merged);
  }
  return [...types.values()]
    .map((type) => ({
      ...type,
      categories: orderCategories(type.categories),
      states: [...type.states].sort(
        (a, b) => rank(a.category) - rank(b.category) || a.state.localeCompare(b.state),
      ),
    }))
    .sort((a, b) => b.total - a.total || a.type.localeCompare(b.type));
}
