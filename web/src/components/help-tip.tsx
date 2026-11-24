import { Info } from 'lucide-react';
import { useEffect, useId, useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { createPortal } from 'react-dom';

import { cn } from '@/lib/utils';

/** Long enough to move the pointer from the button onto the tip without it closing. */
const CLOSE_DELAY_MS = 150;
const TIP_WIDTH_PX = 288;
const GAP_PX = 6;

/**
 * A help tip (F-071): a small "i" button beside a title or figure that explains it in plain words. It opens on
 * hover, on keyboard focus, and on tap or click; it stays open while the pointer is over the button or the tip;
 * Escape, moving away, or tapping elsewhere closes it. The button is named "About <name>" and points to the tip with
 * aria-describedby, so a screen reader reads the text on focus. The tip is rendered at the end of the body and
 * placed with fixed positioning beside its button, so no card can clip or offset it, and it flips above the button
 * near the bottom of the window.
 */
export function HelpTip({
  name,
  children,
  className,
}: {
  name: string;
  children: ReactNode;
  className?: string;
}) {
  const tipId = useId();
  const button = useRef<HTMLButtonElement>(null);
  const tip = useRef<HTMLSpanElement>(null);
  const closing = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const [hovered, setHovered] = useState(false);
  const [focused, setFocused] = useState(false);
  const [pinned, setPinned] = useState(false);
  const [dismissed, setDismissed] = useState(false);
  const [place, setPlace] = useState<{ top: number; left: number; above: boolean } | null>(null);
  const open = !dismissed && (hovered || focused || pinned);

  const enter = () => {
    clearTimeout(closing.current);
    if (!hovered) {
      // A new visit may open a tip that Escape closed last time.
      setDismissed(false);
    }
    setHovered(true);
  };
  const leave = () => {
    clearTimeout(closing.current);
    closing.current = setTimeout(() => {
      setHovered(false);
    }, CLOSE_DELAY_MS);
  };

  useEffect(
    () => () => {
      clearTimeout(closing.current);
    },
    [],
  );

  // Placed beside its button, kept inside the window, and moved with scrolling and resizing while open.
  useLayoutEffect(() => {
    if (!open) {
      return undefined;
    }
    const measure = () => {
      const rect = button.current?.getBoundingClientRect();
      if (rect === undefined) {
        return;
      }
      const above = rect.bottom + 160 > window.innerHeight && rect.top > 160;
      setPlace({
        top: above ? rect.top - GAP_PX : rect.bottom + GAP_PX,
        left: Math.max(8, Math.min(rect.left - 12, window.innerWidth - TIP_WIDTH_PX - 8)),
        above,
      });
    };
    measure();
    window.addEventListener('scroll', measure, true);
    window.addEventListener('resize', measure);
    return () => {
      window.removeEventListener('scroll', measure, true);
      window.removeEventListener('resize', measure);
    };
  }, [open]);

  // A tap or click elsewhere closes a pinned tip.
  useEffect(() => {
    if (!pinned) {
      return undefined;
    }
    const outside = (event: PointerEvent) => {
      const target = event.target as Node;
      if (!button.current?.contains(target) && !tip.current?.contains(target)) {
        setPinned(false);
      }
    };
    document.addEventListener('pointerdown', outside);
    return () => {
      document.removeEventListener('pointerdown', outside);
    };
  }, [pinned]);

  return (
    // The pointer counts as over the tip while it is over the button or the tip itself (WCAG 1.4.13, hoverable).
    <span role="presentation" className="inline-flex" onMouseEnter={enter} onMouseLeave={leave}>
      <button
        ref={button}
        type="button"
        aria-label={`About ${name}`}
        aria-describedby={tipId}
        aria-expanded={open}
        onFocus={() => {
          setFocused(true);
          setDismissed(false);
        }}
        onBlur={() => {
          setFocused(false);
        }}
        onClick={(event) => {
          // A help tip inside a link explains it; it never follows the link.
          event.preventDefault();
          event.stopPropagation();
          if (open && pinned) {
            setPinned(false);
            setDismissed(true);
          } else {
            setPinned(true);
            setDismissed(false);
          }
        }}
        onKeyDown={(event) => {
          if (event.key === 'Escape' && open) {
            event.stopPropagation();
            setPinned(false);
            setDismissed(true);
          }
        }}
        className={cn(
          'relative z-10 inline-flex size-5 shrink-0 items-center justify-center rounded-full text-muted-foreground transition-colors hover:bg-glass hover:text-foreground focus-visible:text-foreground',
          open && 'bg-glass text-foreground',
          className,
        )}
      >
        <Info aria-hidden="true" className="size-3.5" />
      </button>
      {/*
        Always in the page so aria-describedby can read it; shown only while open. Rendered at the end of the body:
        inside a card with a backdrop filter (the glass cards), position: fixed would be relative to the card, not
        the window, and the tip would land far from its button. React still treats it as part of this tip for
        pointer events, so moving onto it keeps it open.
      */}
      {createPortal(
        <span
          ref={tip}
          id={tipId}
          role="tooltip"
          hidden={!open}
          style={place === null ? undefined : { top: place.top, left: place.left }}
          className={cn(
            'fixed z-50 w-72 max-w-[calc(100vw-1rem)] rounded-xl border border-glass-border bg-[var(--app-sidebar-solid)] px-3 py-2 text-left text-xs leading-relaxed font-normal tracking-normal text-foreground normal-case shadow-lg',
            place?.above === true && '-translate-y-full',
          )}
        >
          {children}
        </span>,
        document.body,
      )}
    </span>
  );
}
