# Wishstar logo — Gift Star

A star tied with a bow: the wish is the gift.

Masters are in `final/` (all fills, no live text). `python3 build.py` regenerates the masters, the app's
`Wishstar/wwwroot/resources/logo-mark.svg` sprite and `wishstar_banner.png`. It needs fontTools, the Cantarell font and rsvg-convert.
`board.html` / `slides/` hold the presentation board, and `concepts/` has the first-round concepts.

## Colours

| Role | HEX | RGB | Notes |
|---|---|---|---|
| Bow, wordmark | `#E0527C` | 224 82 124 | Contrast is 3.3:1 on the light page (`#FFF0F3`) and 4.6:1 on the dark page (`#1B1218`) |
| Star | `#FFAE2B` | 255 174 43 | The same in both themes, always used together with the rose |

In the app, the bow uses `--logo-bow`, which is set to the theme's `--primary-ink` (`#C4506E` light, `#FF9EBA` dark),
so it matches the "Wishstar" text next to it. The star stays gold.

## Files

| Use | File |
|---|---|
| Symbol | `wishstar-symbol.svg` (favicon/square/app-icon variants next to it) |
| Horizontal / stacked / wordmark only | `wishstar-horizontal.svg`, `wishstar-stacked.svg`, `wishstar-wordmark.svg` |
| One colour | `*-black.svg`, `*-white.svg`, `*-mono-e0527c.svg` |
| Web icons | `favicon.svg/.ico`, `favicon-16/32/48.png`, `apple-touch-icon.png`, `icon-192/512.png`, `maskable-512.png` |

## Rules

- **Clear space:** keep at least the width of the bow's knot (about 1/8 of the symbol) clear on every side.
- **Minimum size:** the symbol works down to 16 px. Use the horizontal lockup only from 24 px tall.
- **Backgrounds:** the full-colour mark is fine on the light and dark pages, on white, and on dark plum (`#2A1F26`).
  Don't put it on the rose itself (the bow disappears there). Use the white one-colour version on rose or on photos.
- **Wordmark:** Cantarell Bold (SIL OFL), outlined, with a small gold star in place of the i's dot. In the app's UI
  the name stays live text in the app font.
- **Don't:** recolour the star and bow to the same colour (except in the one-colour versions), add ribbon tails,
  outlines, shadows or glows, rotate the star, or stretch the mark.

No trademark search has been done yet. Run one before wider use.
