import { readFileSync } from 'node:fs';

import { describe, expect, it } from 'vitest';

import { webPath } from './paths';

function readWebFile(path: string): string {
  return readFileSync(webPath(path), 'utf8');
}

describe('project configuration', () => {
  it('defines the npm scripts verify.sh runs', () => {
    const pkg = JSON.parse(readWebFile('package.json')) as { scripts: Record<string, string> };

    expect(pkg.scripts.test).toBe('vitest run');
    expect(Object.keys(pkg.scripts)).toEqual(expect.arrayContaining(['lint', 'typecheck', 'test', 'build']));
  });

  it('runs the external-request check as part of the production build', () => {
    const pkg = JSON.parse(readWebFile('package.json')) as { scripts: Record<string, string> };

    expect(pkg.scripts.build).toMatch(/vite build && node scripts\/check-dist\.ts dist$/);
  });

  it('enables strict TypeScript with the extra safety flags', () => {
    const tsconfig = JSON.parse(readWebFile('tsconfig.app.json')) as {
      compilerOptions: Record<string, unknown>;
    };

    expect(tsconfig.compilerOptions).toMatchObject({
      strict: true,
      noUncheckedIndexedAccess: true,
      exactOptionalPropertyTypes: true,
      paths: { '@/*': ['./src/*'] },
    });
  });

  it('lints with typescript-eslint, react-hooks, and jsx-a11y', () => {
    const eslintConfig = readWebFile('eslint.config.js');

    expect(eslintConfig).toContain("from 'typescript-eslint'");
    expect(eslintConfig).toContain("from 'eslint-plugin-react-hooks'");
    expect(eslintConfig).toContain("from 'eslint-plugin-jsx-a11y'");
  });

  it('bundles the Inter font locally and uses it as the UI font', () => {
    const main = readWebFile('src/main.tsx');
    const theme = readWebFile('src/app/theme.css');
    const pkg = JSON.parse(readWebFile('package.json')) as { dependencies: Record<string, string> };

    expect(main).toContain("import '@fontsource-variable/inter';");
    expect(theme).toMatch(/--font-sans:\s*'Inter Variable'/);
    expect(pkg.dependencies).toHaveProperty('@fontsource-variable/inter');
  });

  it('takes icons from the bundled lucide-react package, not an icon font or CDN', () => {
    const pkg = JSON.parse(readWebFile('package.json')) as { dependencies: Record<string, string> };

    expect(pkg.dependencies).toHaveProperty('lucide-react');
    expect(readWebFile('index.html')).not.toMatch(/<link[^>]+(icon|font)[^>]+https?:/i);
  });
});
