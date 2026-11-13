# AdoPulse brand kit

## The mark

A pulse line that turns into a pipeline of three stages, held between two arcs: a heartbeat for your delivery platform. Navy and teal, flat, no gradients.

## Files

| File | Use |
|---|---|
| svg/adopulse-icon.svg | Main app icon (navy tile, teal mark). Default everywhere |
| svg/adopulse-icon-inverted.svg | Teal tile, navy mark. For dark surfaces |
| svg/adopulse-icon-maskable.svg | Full-bleed square for iOS and Android, which round the corners themselves |
| svg/adopulse-icon-mono-navy.svg, -mono-white.svg | Single color, mark knocked out. Print, watermarks, docs |
| svg/adopulse-mark-teal.svg, -mark-navy.svg | Mark only, no tile. In-app header next to the wordmark, loading states |
| svg/favicon.svg | Simplified mark for 16 and 32 px (single peak, no stage dots) |
| svg/adopulse-logo-light.svg | Horizontal logo for light backgrounds |
| svg/adopulse-logo-dark.svg | Horizontal logo for dark backgrounds |
| svg/adopulse-logo-mono-navy.svg, -mono-white.svg | Single-color logos |
| png/ | Raster exports: icon 48 to 1024 px, apple-touch-icon, maskable 512, favicons, logos |
| favicon.ico | 16, 32, 48 px |
| brand-tokens.css | Color tokens for the app theme |
| head-snippet.html | Favicon and theme-color tags for web/index.html |
| gen.py | Regenerates every SVG from one geometry definition |

All SVGs are self-contained: text is converted to paths, so no font is needed at runtime. That matters for the air-gapped install.

## Colors

| Name | Hex | Use |
|---|---|---|
| Navy | #0A0540 | Primary, dark surfaces, text on light |
| Teal | #2EF5C8 | Accent, logo, highlights on dark (13.5:1 on navy) |
| Teal text | #0A6E5A | Teal for text and small icons on white (6.2:1) |
| White | #FFFFFF | Text and marks on navy |

Bright teal on white is only 1.4:1. It is fine inside the logo, but never use it for text, thin lines, or status indicators on a light background. Use Teal text instead.

## Typeface

Wordmark: Inter Display Bold, tracking -1.5%, "Ado" in navy (or white on dark) and "Pulse" in teal. Inter is under the SIL Open Font License. For the app UI, Inter (bundled with the app, not from a CDN) keeps the brand consistent.

## Rules

- Keep clear space around the logo equal to half the icon height.
- Minimum sizes: horizontal logo 120 px wide, icon 24 px. Below 32 px use favicon.svg.
- Don't recolor, stretch, rotate, add shadows or gradients, or put the teal logo on busy or mid-tone backgrounds.
- Don't put the full icon below 32 px: the three stage dots merge into a bar.
