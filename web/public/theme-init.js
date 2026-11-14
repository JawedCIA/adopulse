// Applies the saved theme before first paint, so a manual Light or Dark choice never flashes.
// It is an external file (not inline) so the CSP `script-src 'self'` holds (docs/SECURITY.md).
// The storage key must match THEME_STORAGE_KEY in src/lib/preferences.ts; a test checks it.
(function () {
  var preference = null;
  try {
    preference = window.localStorage.getItem('adopulse.theme');
  } catch {
    preference = null;
  }
  var prefersDark = window.matchMedia('(prefers-color-scheme: dark)').matches;
  var dark = preference === 'dark' || (preference !== 'light' && prefersDark);
  document.documentElement.setAttribute('data-theme', dark ? 'dark' : 'light');
})();
