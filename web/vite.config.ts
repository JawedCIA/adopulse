/// <reference types="vitest/config" />
import { fileURLToPath } from 'node:url';

import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) },
  },
  build: {
    // Never inline assets as data: URIs; fonts as data: would break the CSP (font-src 'self').
    assetsInlineLimit: 0,
  },
  server: {
    // Listens on all interfaces inside the dev container; compose publishes it on 127.0.0.1 only.
    host: '0.0.0.0',
    port: 5173,
    strictPort: true,
    // Set by compose.dev.yaml: file events don't cross a Windows bind mount, so poll instead.
    watch: { usePolling: process.env.VITE_USE_POLLING === 'true' },
    // The API runs separately in development (scripts/dev-stack.sh); the browser only talks to this origin.
    // /hubs carries the live-updates hub (F-026), WebSockets included.
    proxy: {
      '/api': { target: process.env.VITE_API_PROXY ?? 'http://127.0.0.1:5100' },
      '/hubs': { target: process.env.VITE_API_PROXY ?? 'http://127.0.0.1:5100', ws: true },
    },
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    include: ['src/**/*.test.{ts,tsx}', 'scripts/**/*.test.ts'],
    restoreMocks: true,
  },
});
