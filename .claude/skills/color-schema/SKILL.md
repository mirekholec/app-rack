---
name: color-schema
description: The one color scheme of App Rack, valid for everything in the solution (launcher, mini apps, login page, /docs, favicons and launcher icons). Use it whenever you pick or change a color, write CSS, draw an SVG icon or favicon, choose the accent of a new mini app or its launcher tile, or style a state such as an error, a selection or a focus ring.
---

# Color scheme

App Rack has one light, blue color scheme. Every page looks like part of the same product, so never invent colors:
take them from `src/AppRack/wwwroot/theme.css`, which is the single source of every color.

## Rules

- Light theme only, white background. No dark mode, no `prefers-color-scheme`.
- Pastel blues for surfaces and accents, the darker blue `--color-primary` for buttons and active states, red
  (`--color-danger`) only for errors and destructive actions. No other hues: success and info stay blue.
- In CSS use only the `var(--...)` tokens of `theme.css`, never hex or `rgb()` values. A color that is missing becomes
  a new token in `theme.css` built from the shades below, not a value in an app's stylesheet.
- Hex values are allowed only in `theme.css`, in SVG favicons and in the inline SVG icons of the launcher tiles
  (`wwwroot/index.html`), because SVG files cannot read CSS variables.

## Tokens (`theme.css`)

- Shades: `--blue-50` ... `--blue-950` and `--red-50`, `--red-200`, `--red-700`, `--red-800`. Use them to define
  tokens, not directly in app styles.
- Surfaces and lines: `--color-bg`, `--color-surface`, `--color-surface-subtle`, `--color-surface-muted`,
  `--color-border`, `--color-border-strong`, `--color-overlay`.
- Text: `--color-text`, `--color-text-secondary`, `--color-text-muted`, `--color-text-subtle` (placeholders and icons
  only).
- Brand: `--color-primary` (+ `-hover`, `-contrast`, `-soft`, `-subtle`), `--color-accent` (+ `-hover`, `-contrast`,
  `-strong`), `--color-link` (+ `-hover`), `--color-focus`, `--color-focus-ring`, `--color-selection`.
- States: `--color-success`, `--color-info` (both blue, with `-soft`), `--color-danger` (+ `-hover`, `-soft`,
  `-border`).
- Shadows use the same dark blue: `--shadow-sm`, `--shadow`, `--shadow-lg`.

## Accent of a mini app

Each mini app has its own blue, used as the background of its `favicon.svg` and as `--accent` of its launcher tile
(`<a class="tile" href="/{app}/" style="--accent: #...">`). Both use the same value.

1. Pick a shade from the blue scale of `theme.css`, `--blue-400` or darker, so a white icon stays readable on it.
2. It must not be taken yet. Check before you pick:
   - `--accent:` of every tile in `src/AppRack/wwwroot/index.html`
   - the background `fill` of every `src/AppRack/wwwroot/*/favicon.svg` and of `wwwroot/favicon.svg`, the icon of
     App Rack itself
3. When every blue of the scale is taken, use a blue between two shades of the scale; never another hue.

Icons on the accent are white strokes (`stroke="#ffffff"`), like the existing favicons. After a change of a
favicon run `scripts/touch-icons.sh`, which makes the iPhone home screen icon from it.
