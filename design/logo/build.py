"""Builds the Wishstar "Gift Star" logo masters (fills only, no strokes or live text).

Run: python3 design/logo/build.py   (needs fontTools; wordmark is Cantarell 700, OFL, outlined)
"""
import math
import os
import subprocess

from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "final")
WWW = os.path.join(HERE, "..", "..", "Wishstar", "wwwroot", "resources")
ROSE = "#E0527C"  # bow + wordmark: 3.3:1 on the light page, 4.6:1 on the dark page
GOLD = "#FFAE2B"  # star


def f(v):
    return f"{v:.2f}".rstrip("0").rstrip(".")


def rounded_poly(pts, radii):
    """Closed polygon with each corner rounded by a quadratic curve cutting `radii[i]` along both edges."""
    n = len(pts)
    segs = []
    for i in range(n):
        p, v, q = pts[i - 1], pts[i], pts[(i + 1) % n]
        def toward(a, d):
            dx, dy = a[0] - v[0], a[1] - v[1]
            l = math.hypot(dx, dy)
            return (v[0] + dx / l * d, v[1] + dy / l * d)
        a, b = toward(p, radii[i]), toward(q, radii[i])
        segs.append((a, v, b))
    d = f"M{f(segs[0][2][0])} {f(segs[0][2][1])}"
    for a, v, b in segs[1:] + segs[:1]:
        d += f" L{f(a[0])} {f(a[1])} Q{f(v[0])} {f(v[1])} {f(b[0])} {f(b[1])}"
    return d + "Z"


def star(cx, cy, R, ratio=0.5, tip=14, inner=6):
    pts = []
    for i in range(10):
        a = math.radians(-90 + i * 36)
        d = R if i % 2 == 0 else R * ratio
        pts.append((cx + d * math.cos(a), cy + d * math.sin(a)))
    return rounded_poly(pts, [tip if i % 2 == 0 else inner for i in range(10)])


def bow(cx, cy, s=1.0):
    """Two loops and a knot centred on (cx, cy), tied on the star's top point."""
    def P(x, y):
        return f"{f(cx + x * s)} {f(cy + y * s)}"
    loops = (
        f"M{P(-6, -2)} C{P(-30, -38)} {P(-70, -40)} {P(-70, -12)} C{P(-70, 14)} {P(-30, 12)} {P(-6, 6)}Z "
        f"M{P(6, -2)} C{P(30, -38)} {P(70, -40)} {P(70, -12)} C{P(70, 14)} {P(30, 12)} {P(6, 6)}Z "
    )
    knot = rounded_poly([(cx - 13 * s, cy - 13 * s), (cx + 13 * s, cy - 13 * s),
                         (cx + 13 * s, cy + 13 * s), (cx - 13 * s, cy + 13 * s)], [7 * s] * 4)
    # separate paths: the loops wind opposite ways, so one nonzero path would punch holes at the knot
    return [loops, knot]


def symbol(star_paint=f'fill="{GOLD}"', bow_paint=f'fill="{ROSE}"'):
    # one drawing for all sizes: no ribbon tails, so it holds at 16 px without a separate cut
    st = star(128, 156, 98, ratio=0.52, tip=17, inner=8)
    return f'<path {star_paint} d="{st}"/>' + "".join(f'<path {bow_paint} d="{d}"/>' for d in bow(128, 58, s=1.3))


def wordmark(height_px):
    """'Wishstar' in Cantarell 700, outlined; the i's dot becomes a small gold star. Returns (svg, width)."""
    path = subprocess.check_output(["fc-match", "-f", "%{file}", "Cantarell"]).decode()
    font = instantiateVariableFont(TTFont(path), {"wght": 700})
    gs, cmap, hmtx = font.getGlyphSet(), font.getBestCmap(), font["hmtx"]
    upm = font["head"].unitsPerEm
    scale = height_px / font["OS/2"].sCapHeight
    x, parts, ix = 0, [], None
    track = 0.01 * upm
    for ch in "Wishstar":
        name = "dotlessi" if ch == "i" else cmap[ord(ch)]
        pen = SVGPathPen(gs)
        gs[name].draw(TransformPen(pen, (scale, 0, 0, -scale, x * scale, 0)))
        parts.append(pen.getCommands())
        if ch == "i":
            ix = (x + hmtx[name][0] / 2) * scale
        x += hmtx[name][0] + track
    word = f'<path fill="{ROSE}" d="{" ".join(parts)}"/>'
    xh = font["OS/2"].sxHeight * scale
    dot = f'<path fill="{GOLD}" d="{star(ix, -xh - 0.27 * height_px, 0.17 * height_px, 0.5, 2, 1)}"/>'
    return word + dot, (x - track) * scale


def svg(w, h, body, title="Wishstar logo"):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {f(w)} {f(h)}" role="img">'
            f"<title>{title}</title>{body}</svg>\n")


def main():
    os.makedirs(OUT, exist_ok=True)
    # app header sprite: the bow takes the theme's --logo-bow (set to --primary-ink in app.css)
    sprite = symbol(f'style="fill:var(--logo-star,{GOLD})"', f'style="fill:var(--logo-bow,{ROSE})"')
    open(os.path.join(WWW, "logo-mark.svg"), "w").write(
        f'<svg xmlns="http://www.w3.org/2000/svg"><symbol id="mark" viewBox="0 0 256 256">{sprite}</symbol></svg>\n')
    write = lambda n, s: open(os.path.join(OUT, n), "w").write(s)
    write("wishstar-symbol.svg", svg(256, 256, symbol()))

    cap = 104  # wordmark cap height vs. 256 symbol
    wm, ww = wordmark(cap)
    gap = 56
    # horizontal: wordmark baseline sits where the star's lower points visually rest
    base = 206
    write("wishstar-horizontal.svg", svg(256 + gap + ww, 256,
          symbol() + f'<g transform="translate({256 + gap} {base})">{wm}</g>'))
    write("wishstar-wordmark.svg", svg(ww, cap * 1.62,
          f'<g transform="translate(0 {f(cap * 1.32)})">{wm}</g>'))
    # stacked: symbol over centred wordmark
    W = max(ww, 256)
    write("wishstar-stacked.svg", svg(W, 256 + 40 + cap * 1.32,
          f'<g transform="translate({f((W - 256) / 2)} 0)">{symbol()}</g>'
          f'<g transform="translate({f((W - ww) / 2)} {f(256 + 40 + cap * 1.12)})">{wm}</g>'))



    # social banner (og:image, 1500×500), rendered to PNG with rsvg-convert
    hw, sc = 256 + gap + ww, 900 / (256 + gap + ww)
    write("wishstar-banner.svg", svg(1500, 500,
          '<rect width="1500" height="500" fill="#FFF0F3"/>'
          f'<g transform="translate({f((1500 - hw * sc) / 2)} 95) scale({f(sc)})">{symbol()}'
          f'<g transform="translate({256 + gap} {base})">{wm}</g></g>'
          f'<text x="750" y="{f(95 + 256 * sc + 90)}" text-anchor="middle" font-family="Cantarell" '
          'font-size="40" fill="#7A6F73">Made by Lyvielle</text>'))
    subprocess.run(["rsvg-convert", "-w", "1500", "-h", "500", os.path.join(OUT, "wishstar-banner.svg"),
                    "-o", os.path.join(WWW, "wishstar_banner.png")], check=True)


if __name__ == "__main__":
    main()
