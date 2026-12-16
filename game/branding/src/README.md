# Startup branding SVG sources

These SVG files are original MS2Godot project art matching `game/icon.svg` (isometric `M`/`S`/`2` letter-cube, gridded orange backdrop, and outlined `MS2Godot` wordmark paths from Noto Sans Black, SIL OFL; no game assets or third-party logos).

This folder carries `.gdignore` and is listed in `exclude_filter` (`branding/src/*`) in `game/export_presets.cfg`, so Godot neither imports these SVGs nor packs them into `MS2Godot.pck`.

## Re-rendering the PNGs

From the repository root (requires `rsvg-convert` from `librsvg` and Python Pillow for 8-bit RGB lossless compression):

```bash
rsvg-convert -w 1920 -h 1080 game/branding/src/ms2-cover.svg -o game/branding/ms2-cover.png
rsvg-convert -w 1920 -h 1080 game/branding/src/ms2-cover-nocube.svg -o game/branding/ms2-cover-nocube.png
rsvg-convert -w 512 -h 512 game/branding/src/ms2-cube-left-m.svg -o game/branding/ms2-cube-left-m.png
rsvg-convert -w 512 -h 512 game/branding/src/ms2-cube-right-s.svg -o game/branding/ms2-cube-right-s.png
rsvg-convert -w 512 -h 512 game/branding/src/ms2-cube-top-2.svg -o game/branding/ms2-cube-top-2.png
python3 -c '
from PIL import Image
for name in ("ms2-cover", "ms2-cover-nocube", "ms2-cube-left-m", "ms2-cube-right-s", "ms2-cube-top-2"):
    p = f"game/branding/{name}.png"
    Image.open(p).convert("RGB").save(p, format="PNG", optimize=True, compress_level=9)
'
```
