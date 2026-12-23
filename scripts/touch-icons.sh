#!/bin/sh
# Makes the iPhone home screen icon (apple-touch-icon.png, 180 x 180) from every favicon.svg in wwwroot.
# iOS does not read SVG icons and rounds the corners itself, so the app's blue fills the whole square.
# Needs rsvg-convert (macOS: brew install librsvg, Debian/Ubuntu: apt install librsvg2-bin).
# Run it after every change of a favicon.
set -eu
root="$(cd "$(dirname "$0")/../src/AppRack/wwwroot" && pwd)"

for svg in "$root/favicon.svg" "$root"/*/favicon.svg; do
  # The first shape of every favicon is its background.
  color="$(grep -o 'fill="#[0-9a-fA-F]*"' "$svg" | head -n 1 | cut -d'"' -f2)"
  sed "1s|<svg[^>]*>|&<rect width=\"100%\" height=\"100%\" fill=\"$color\"/>|" "$svg" \
    | rsvg-convert --width 180 --height 180 --output "$(dirname "$svg")/apple-touch-icon.png"
done
