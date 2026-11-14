import { existsSync } from 'node:fs';
import { resolve } from 'node:path';

// Vitest runs with web/ as the working directory (npm --prefix web test). Tests that read
// project files resolve them from there; `new URL(..., import.meta.url)` is not a file URL
// under jsdom, and Vite rewrites that pattern into asset imports.
const webRoot = process.cwd();

if (!existsSync(resolve(webRoot, 'vite.config.ts'))) {
  throw new Error(`Tests must run from web/, but the working directory is ${webRoot}`);
}

/** Absolute path of a file relative to web/. */
export function webPath(...segments: string[]): string {
  return resolve(webRoot, ...segments);
}

/** Absolute path of a file relative to the repository root. */
export function repoPath(...segments: string[]): string {
  return resolve(webRoot, '..', ...segments);
}
