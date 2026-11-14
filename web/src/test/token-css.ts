import { readFileSync } from 'node:fs';

import { webPath } from './paths';

// Reads the theme's custom properties from the CSS files, for token and contrast tests.
// brand-tokens.css comes first, so app tokens.css overrides it, exactly as in the browser.

export type Tokens = Map<string, string>;

const css = ['brand-tokens.css', 'tokens.css']
  .map((file) => readFileSync(webPath('src/app', file), 'utf8'))
  .join('\n')
  .replace(/\/\*[\s\S]*?\*\//g, '');

/** The declarations in blocks whose selector is exactly `selector` (quote style ignored). */
export function tokensFor(selector: string): Tokens {
  const tokens: Tokens = new Map();
  for (const [, blockSelector = '', body = ''] of css.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
    if (blockSelector.trim().replaceAll("'", '"') !== selector) {
      continue;
    }
    for (const [, name = '', value = ''] of body.matchAll(/(--[\w-]+)\s*:\s*([^;]+);/g)) {
      tokens.set(name, value.trim());
    }
  }
  return tokens;
}

/** The effective tokens for a theme: dark inherits every light value it does not override. */
export function themeTokens(theme: 'light' | 'dark'): Tokens {
  const light = tokensFor(':root');
  return theme === 'light' ? light : new Map([...light, ...tokensFor(':root[data-theme="dark"]')]);
}
