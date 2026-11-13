"""Generate the AdoPulse brand SVG set from one geometry definition."""
from pathlib import Path
from fontTools.ttLib import TTFont
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen

OUT = Path("out/svg"); OUT.mkdir(parents=True, exist_ok=True)

NAVY = "#0A0540"
TEAL = "#2EF5C8"
WHITE = "#FFFFFF"

# ---- Icon geometry (1024 x 1024) ------------------------------------------
RX = 232
ARC_TOP = "M197 356A352 352 0 0 1 827 356"
ARC_BOTTOM = "M197 668A352 352 0 0 0 827 668"
PULSE = "M135 512H222L263 611L341 340L401 574L428 512H841"
DOTS = [(525, 512), (682, 512), (841, 512)]
DOT_R = 62

def marks(color, arc_w=64, pulse_w=58):
    dots = "".join(f'<circle cx="{x}" cy="{y}" r="{DOT_R}"/>' for x, y in DOTS)
    return (f'<g fill="none" stroke="{color}" stroke-linecap="round" stroke-linejoin="round">'
            f'<path d="{ARC_TOP}" stroke-width="{arc_w}"/><path d="{ARC_BOTTOM}" stroke-width="{arc_w}"/>'
            f'<path d="{PULSE}" stroke-width="{pulse_w}"/></g><g fill="{color}">{dots}</g>')

# Favicon: fewer, thicker shapes so it reads at 16 px.
FAV_ARCS = "M210 320A350 350 0 0 1 814 320M210 704A350 350 0 0 0 814 704"
FAV_PULSE = "M170 512H380L478 286L576 512H854"

def fav_marks(color):
    return (f'<g fill="none" stroke="{color}" stroke-linecap="round" stroke-linejoin="round">'
            f'<path d="{FAV_ARCS}" stroke-width="120"/><path d="{FAV_PULSE}" stroke-width="116"/></g>')

def svg(w, h, body, title):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" role="img" aria-label="{title}">'
            f'<title>{title}</title>{body}</svg>\n')

def icon_body(bg, fg, fav=False):
    m = fav_marks(fg) if fav else marks(fg)
    return f'<rect width="1024" height="1024" rx="{RX}" fill="{bg}"/>{m}'

def full_bleed_body(bg, fg):
    """Square tile without rounded corners: iOS and Android apply their own mask."""
    return f'<rect width="1024" height="1024" fill="{bg}"/>{marks(fg)}'

def knockout_body(color, fav=False):
    """Single-color icon: solid tile with the marks cut out (works on any background)."""
    m = fav_marks("#000") if fav else marks("#000")
    mid = "adopulse-knockout-" + color.lstrip("#").lower() + ("-fav" if fav else "")  # unique per variant
    return (f'<defs><mask id="{mid}"><rect width="1024" height="1024" fill="#fff"/>{m}</mask></defs>'
            f'<rect width="1024" height="1024" rx="{RX}" fill="{color}" mask="url(#{mid})"/>')

# ---- Wordmark: Inter Display Bold glyphs converted to paths ----------------
FONT = TTFont("/usr/share/fonts/opentype/inter/InterDisplay-Bold.otf")
GS = FONT.getGlyphSet(); CMAP = FONT.getBestCmap(); UPM = FONT["head"].unitsPerEm
CAP = FONT["OS/2"].sCapHeight
TRACKING = -0.015  # em

def word_paths(text, size, x0, baseline):
    """Return (svg path d, advance) for text at font size, origin x0, baseline y."""
    s = size / UPM
    x = 0.0; ds = []
    for ch in text:
        g = CMAP[ord(ch)]
        pen = SVGPathPen(GS)
        GS[g].draw(TransformPen(pen, (s, 0, 0, -s, x0 + x, baseline)))
        ds.append(pen.getCommands())
        x += GS[g].width * s + TRACKING * size
    return " ".join(ds), x - TRACKING * size

def logo(icon, ado_color, pulse_color, title):
    H = 240                       # icon height
    cap = 0.48 * H                # cap height of the wordmark
    size = cap / CAP * UPM
    gap = 0.22 * H
    baseline = H / 2 + cap / 2
    ado_d, ado_w = word_paths("Ado", size, H + gap, baseline)
    pul_d, pul_w = word_paths("Pulse", size, H + gap + ado_w + TRACKING * size, baseline)
    width = round(H + gap + ado_w + pul_w + TRACKING * size + 4)
    body = (f'<svg x="0" y="0" width="{H}" height="{H}" viewBox="0 0 1024 1024">{icon}</svg>'
            f'<path d="{ado_d}" fill="{ado_color}"/><path d="{pul_d}" fill="{pulse_color}"/>')
    return svg(width, H, body, title)

files = {
    "adopulse-icon.svg":            svg(1024, 1024, icon_body(NAVY, TEAL), "AdoPulse"),
    "adopulse-icon-inverted.svg":   svg(1024, 1024, icon_body(TEAL, NAVY), "AdoPulse"),
    "adopulse-icon-mono-navy.svg":  svg(1024, 1024, knockout_body(NAVY), "AdoPulse"),
    "adopulse-icon-mono-white.svg": svg(1024, 1024, knockout_body(WHITE), "AdoPulse"),
    "adopulse-mark-teal.svg":       svg(1024, 1024, marks(TEAL), "AdoPulse"),
    "adopulse-mark-navy.svg":       svg(1024, 1024, marks(NAVY), "AdoPulse"),
    "adopulse-icon-maskable.svg":   svg(1024, 1024, full_bleed_body(NAVY, TEAL), "AdoPulse"),
    "favicon.svg":                  svg(1024, 1024, icon_body(NAVY, TEAL, fav=True), "AdoPulse"),
    "favicon-mono-navy.svg":        svg(1024, 1024, knockout_body(NAVY, fav=True), "AdoPulse"),
    "adopulse-logo-light.svg":      logo(icon_body(NAVY, TEAL), NAVY, TEAL, "AdoPulse"),
    "adopulse-logo-dark.svg":       logo(icon_body(TEAL, NAVY), WHITE, TEAL, "AdoPulse"),
    "adopulse-logo-mono-navy.svg":  logo(knockout_body(NAVY), NAVY, NAVY, "AdoPulse"),
    "adopulse-logo-mono-white.svg": logo(knockout_body(WHITE), WHITE, WHITE, "AdoPulse"),
}
for name, content in files.items():
    (OUT / name).write_text(content)
print("\n".join(f"{n}: {len(c)} bytes" for n, c in files.items()))
