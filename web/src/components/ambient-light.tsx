/**
 * Decorative teal and indigo light behind the app (F-005): two soft glows and two thin arcs,
 * echoing the AdoPulse pulse line. Hidden from assistive technology and never clickable.
 */
export function AmbientLight() {
  return (
    <div
      data-slot="ambient-light"
      aria-hidden="true"
      className="pointer-events-none fixed inset-0 z-0 overflow-hidden"
    >
      <div className="ambient-glow ambient-glow-indigo -top-40 right-[-10%] size-[38rem] opacity-60" />
      <div className="ambient-glow ambient-glow-teal bottom-[-18rem] left-[10%] size-[32rem] opacity-30" />
      <svg
        className="absolute top-0 right-0 h-[22rem] w-[48rem] max-w-full"
        viewBox="0 0 768 352"
        fill="none"
        preserveAspectRatio="xMaxYMin slice"
      >
        <defs>
          <linearGradient id="ambient-arc-top" x1="0" y1="1" x2="1" y2="0">
            <stop offset="0" className="[stop-color:var(--app-indigo)]" stopOpacity="0" />
            <stop offset="0.55" className="[stop-color:var(--app-indigo)]" stopOpacity="0.6" />
            <stop offset="0.85" className="[stop-color:var(--ap-teal)]" stopOpacity="0.9" />
            <stop offset="1" className="[stop-color:var(--ap-teal)]" stopOpacity="0" />
          </linearGradient>
        </defs>
        <path
          d="M120 330 C 330 300, 420 70, 610 40 S 760 70, 800 110"
          stroke="url(#ambient-arc-top)"
          strokeWidth="10"
          className="opacity-25 blur-md"
        />
        <path
          d="M120 330 C 330 300, 420 70, 610 40 S 760 70, 800 110"
          stroke="url(#ambient-arc-top)"
          strokeWidth="1.5"
          className="opacity-80"
        />
      </svg>
      <svg
        className="absolute bottom-0 left-0 h-[18rem] w-[44rem] max-w-full md:left-64"
        viewBox="0 0 704 288"
        fill="none"
        preserveAspectRatio="xMinYMax slice"
      >
        <defs>
          <linearGradient id="ambient-arc-bottom" x1="0" y1="0" x2="1" y2="1">
            <stop offset="0" className="[stop-color:var(--ap-teal)]" stopOpacity="0.9" />
            <stop offset="0.5" className="[stop-color:var(--app-indigo)]" stopOpacity="0.6" />
            <stop offset="1" className="[stop-color:var(--app-indigo)]" stopOpacity="0" />
          </linearGradient>
        </defs>
        <path
          d="M-20 20 C 120 140, 300 250, 520 240 S 690 200, 720 190"
          stroke="url(#ambient-arc-bottom)"
          strokeWidth="10"
          className="opacity-25 blur-md"
        />
        <path
          d="M-20 20 C 120 140, 300 250, 520 240 S 690 200, 720 190"
          stroke="url(#ambient-arc-bottom)"
          strokeWidth="1.5"
          className="opacity-80"
        />
      </svg>
    </div>
  );
}
