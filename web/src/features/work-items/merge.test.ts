import { describe, expect, it } from 'vitest';

import type { ProjectWorkItems, TypeCounts } from './api';
import { mergeTypes } from './merge';

function project(name: string, types: TypeCounts[]): ProjectWorkItems {
  return {
    collection: 'DefaultCollection',
    project: name,
    total: types.reduce((sum, type) => sum + type.total, 0),
    complete: true,
    source: 'wiql',
    categories: [],
    types,
  };
}

describe('mergeTypes', () => {
  it('sums a type across projects by category and by state, largest type first', () => {
    const merged = mergeTypes([
      project('Platform', [
        {
          type: 'Bug',
          total: 5,
          categories: [
            { category: 'Completed', count: 3 },
            { category: 'Proposed', count: 2 },
          ],
          states: [
            { state: 'Closed', category: 'Completed', count: 3 },
            { state: 'New', category: 'Proposed', count: 2 },
          ],
        },
        { type: 'Task', total: 1, categories: [{ category: 'Proposed', count: 1 }], states: [] },
      ]),
      project('Support', [
        {
          type: 'Bug',
          total: 4,
          categories: [{ category: 'Completed', count: 4 }],
          states: [
            { state: 'Closed', category: 'Completed', count: 1 },
            { state: 'Done', category: 'Completed', count: 3 },
          ],
        },
      ]),
    ]);

    expect(merged.map((type) => type.type)).toEqual(['Bug', 'Task']);
    const bug = merged[0];
    expect(bug?.total).toBe(9);
    expect(bug?.categories).toEqual([
      { category: 'Proposed', count: 2 },
      { category: 'Completed', count: 7 },
    ]);
    expect(bug?.states).toEqual([
      { state: 'New', category: 'Proposed', count: 2 },
      { state: 'Closed', category: 'Completed', count: 4 },
      { state: 'Done', category: 'Completed', count: 3 },
    ]);
  });
});
