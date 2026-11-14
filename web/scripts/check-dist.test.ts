// @vitest-environment node
import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

import { describe, expect, it } from 'vitest';

import { checkDist } from './check-dist.ts';

const cleanHtml = `<!doctype html>
<html><head>
<link rel="icon" href="/favicon.ico">
<script src="/theme-init.js"></script>
<script type="module" crossorigin src="/assets/index-abc.js"></script>
<link rel="stylesheet" crossorigin href="/assets/index-abc.css">
</head><body><div id="root"></div></body></html>`;

function distWith(files: Record<string, string>): string {
  const dir = mkdtempSync(join(tmpdir(), 'check-dist-'));
  for (const [path, content] of Object.entries(files)) {
    mkdirSync(join(dir, path, '..'), { recursive: true });
    writeFileSync(join(dir, path), content);
  }
  return dir;
}

describe('checkDist', () => {
  it('passes a clean build', () => {
    const dir = distWith({
      'index.html': cleanHtml,
      'assets/index-abc.css': '@font-face{src:url(/assets/inter-latin.woff2) format("woff2")}',
      'assets/index-abc.js': 'const ns="http://www.w3.org/2000/svg";',
    });

    expect(checkDist(dir)).toEqual([]);
  });

  it('flags an external stylesheet or font in HTML', () => {
    const dir = distWith({
      'index.html': cleanHtml.replace(
        '</head>',
        '<link rel="stylesheet" href="https://fonts.googleapis.com/css2?family=Inter"></head>',
      ),
    });

    expect(checkDist(dir)).toEqual([
      expect.stringContaining('index.html: external URL https://fonts.googleapis.com'),
    ]);
  });

  it('flags a protocol-relative CDN script in HTML', () => {
    const dir = distWith({
      'index.html': cleanHtml.replace('</head>', '<script src="//cdn.example.com/lib.js"></script></head>'),
    });

    expect(checkDist(dir)).toEqual([expect.stringContaining('index.html: external URL //cdn.example.com')]);
  });

  it('flags an inline script, an inline style block, and a style attribute', () => {
    const dir = distWith({
      'index.html': cleanHtml
        .replace('</head>', '<script>window.x=1</script><style>body{}</style></head>')
        .replace('<div id="root">', '<div id="root" style="color:red">'),
    });

    expect(checkDist(dir)).toEqual([
      expect.stringContaining('index.html: inline script'),
      expect.stringContaining('index.html: inline <style> block'),
      expect.stringContaining('index.html: inline style attribute'),
    ]);
  });

  it('flags external url() and @import in CSS', () => {
    const dir = distWith({
      'index.html': cleanHtml,
      'assets/a.css':
        '@import url("https://cdn.example.com/x.css");body{background:url(//img.example.com/a.png)}',
    });

    expect(checkDist(dir)).toEqual([
      expect.stringContaining('assets/a.css: external URL https://cdn.example.com/x.css'),
      expect.stringContaining('assets/a.css: external URL //img.example.com/a.png'),
    ]);
  });

  it('flags an external URL in JS that is not on the allowlist', () => {
    const dir = distWith({
      'index.html': cleanHtml,
      'assets/a.js': 'fetch("https://telemetry.example.com/collect")',
    });

    expect(checkDist(dir)).toEqual([
      expect.stringContaining('assets/a.js: external URL https://telemetry.example.com'),
    ]);
  });

  it('allows a JS URL that matches the allowlist', () => {
    const dir = distWith({
      'index.html': cleanHtml,
      'assets/a.js': 'throw Error("see https://docs.example.com/errors/1")',
    });

    expect(checkDist(dir, ['https://docs.example.com/errors/'])).toEqual([]);
  });

  it('matches an allowlist entry without a trailing slash exactly, not as a prefix', () => {
    const dir = distWith({
      'index.html': cleanHtml,
      'assets/a.js': 'new URL(p,"http://localhost");fetch("http://localhost.evil.example/x")',
    });

    expect(checkDist(dir, ['http://localhost'])).toEqual([
      expect.stringContaining('assets/a.js: external URL http://localhost.evil.example/x'),
    ]);
  });

  it('fails when the folder has no index.html', () => {
    const dir = distWith({ 'assets/a.js': '' });

    expect(checkDist(dir)).toEqual([expect.stringContaining('index.html not found')]);
  });
});
