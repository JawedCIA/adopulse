// Checks a production build for anything that would make the browser leave the origin or
// break the CSP in docs/SECURITY.md: external URLs, and inline scripts or styles (F-002).
// Runs at the end of `npm run build`. Usage: node scripts/check-dist.ts <dist-dir>
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { extname, join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';

/**
 * URLs that appear as plain strings inside bundled libraries but are never fetched.
 * An entry ending in "/" matches that prefix; any other entry must match exactly.
 * Every entry needs a reason. Anything else external in JS fails the build.
 */
export const JS_URL_ALLOWLIST: readonly string[] = [
  // XML namespace identifiers (SVG, XHTML, MathML, XLink) that React DOM compares against.
  'http://www.w3.org/',
  // React's production error messages link to its error decoder; nothing is requested.
  'https://react.dev/errors/',
  // React Router: base for `new URL()` when parsing paths without a window origin; never requested.
  'http://localhost',
  // React Router: documentation link inside a developer error message.
  'https://reactrouter.com/en/main/routers/picking-a-router.',
  // zod: $schema identifiers it writes into generated JSON Schema; never requested.
  'https://json-schema.org/draft/2020-12/schema',
  'http://json-schema.org/draft-07/schema#',
  'http://json-schema.org/draft-04/schema#',
  // zod: its IPv6 check parses this string locally with new URL(); nothing is requested.
  'http://[${e}]',
  // @microsoft/signalr (F-026): documentation links inside its log and error messages; never requested.
  'https://learn.microsoft.com/aspnet/core/signalr/javascript-client#bsleep',
  'https://aka.ms/signalr-core-differences',
  // Rolldown's stand-in for `require`, which @microsoft/signalr calls only under Node.js (its ws and fetch
  // transports): a documentation link in the error it would throw; never requested.
  'https://rolldown.rs/in-depth/bundling-cjs#require-external-modules',
];

function isAllowed(url: string, allowlist: readonly string[]): boolean {
  return allowlist.some((entry) => (entry.endsWith('/') ? url.startsWith(entry) : url === entry));
}

const EXTERNAL = /^(?:[a-z][a-z0-9+.-]*:)?\/\//i;

export function checkDist(dir: string, jsAllowlist: readonly string[] = JS_URL_ALLOWLIST): string[] {
  const files = listFiles(dir);
  const findings: string[] = [];

  if (!files.some((file) => relative(dir, file) === 'index.html')) {
    findings.push(`${dir}: index.html not found (is this a build folder?)`);
  }

  for (const file of files) {
    const name = relative(dir, file).replaceAll('\\', '/');
    const content = readFileSync(file, 'utf8');
    switch (extname(file)) {
      case '.html':
        findings.push(...checkHtml(name, content));
        break;
      case '.css':
        findings.push(...checkCss(name, content));
        break;
      case '.js':
      case '.mjs':
        findings.push(...checkJs(name, content, jsAllowlist));
        break;
      default:
        break;
    }
  }
  return findings;
}

function checkHtml(name: string, html: string): string[] {
  const findings: string[] = [];
  for (const match of html.matchAll(
    /\s(?:src|href|srcset|action|formaction|poster|data)\s*=\s*["']([^"']*)["']/gi,
  )) {
    const url = (match[1] ?? '').trim();
    if (EXTERNAL.test(url)) {
      findings.push(`${name}: external URL ${url}`);
    }
  }
  for (const match of html.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/gi)) {
    const attributes = match[1] ?? '';
    const body = match[2] ?? '';
    if (!/\ssrc\s*=/i.test(attributes) || body.trim() !== '') {
      findings.push(`${name}: inline script`);
    }
  }
  if (/<style\b/i.test(html)) {
    findings.push(`${name}: inline <style> block`);
  }
  if (/<[^>]+\sstyle\s*=/i.test(html)) {
    findings.push(`${name}: inline style attribute`);
  }
  return findings;
}

function checkCss(name: string, css: string): string[] {
  const findings: string[] = [];
  for (const match of css.matchAll(/@import\s+(?:url\(\s*)?["']?([^"')\s;]+)|url\(\s*["']?([^"')\s]+)/gi)) {
    const url = (match[1] ?? match[2] ?? '').trim();
    if (EXTERNAL.test(url)) {
      findings.push(`${name}: external URL ${url}`);
    }
  }
  return findings;
}

function checkJs(name: string, js: string, allowlist: readonly string[]): string[] {
  const findings: string[] = [];
  for (const match of js.matchAll(/https?:\/\/[^\s"'`)\\]+/gi)) {
    const url = match[0];
    if (!isAllowed(url, allowlist)) {
      findings.push(`${name}: external URL ${url}`);
    }
  }
  return findings;
}

function listFiles(dir: string): string[] {
  let entries: string[];
  try {
    entries = readdirSync(dir);
  } catch {
    return [];
  }
  return entries.flatMap((entry) => {
    const path = join(dir, entry);
    return statSync(path).isDirectory() ? listFiles(path) : [path];
  });
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const dir = process.argv[2] ?? 'dist';
  const findings = checkDist(dir);
  if (findings.length > 0) {
    console.error(`check-dist: ${String(findings.length)} problem(s) in ${dir}:`);
    for (const finding of findings) {
      console.error(`  ${finding}`);
    }
    process.exit(1);
  }
  console.log(`check-dist: ${dir} has no external URLs and no inline scripts or styles`);
}
