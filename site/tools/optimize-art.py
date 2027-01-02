#!/usr/bin/env python3
"""Turns a painting into the WebP files the home page uses, and records its size in src/assets/art/manifest.json.

    python3 site/tools/optimize-art.py <name> <picture>

<name> is one of the slots in homePage (build.mjs): harbour, fight, aria, wraith, desk, bell-ringer, party, morning, and
head-<page> for the band at the top of a long page (head-lost is the page for a wrong address). A slot with no
picture is left out of the page. Transparency is kept. Writes <name>.webp and <name>-small.webp (half the width, for phones).
"""
import json
import sys
from pathlib import Path
from PIL import Image

WIDTHS = {"harbour": 2240, "morning": 1920, "desk": 1400, "party": 1200, "fight": 1920, "aria": 860, "wraith": 860, "bell-ringer": 920,
          "head-install": 1920, "head-systems": 1920, "head-guide": 1640, "head-make-a-system": 1920,
          "head-whats-new": 1920, "head-privacy": 1920, "head-lost": 1920}

name, source = sys.argv[1], Path(sys.argv[2])
if name not in WIDTHS:
    sys.exit(f"unknown slot {name!r}: use one of {', '.join(WIDTHS)}")
out = Path(__file__).resolve().parent.parent / "src" / "assets" / "art"
out.mkdir(parents=True, exist_ok=True)

image = Image.open(source)
image = image.convert("RGBA" if image.has_transparency_data else "RGB")
width = min(WIDTHS[name], image.width)
sizes = {}
for suffix, w in (("", width), ("-small", width // 2)):
    h = round(image.height * w / image.width)
    file = out / f"{name}{suffix}.webp"
    image.resize((w, h), Image.LANCZOS).save(file, "WEBP", quality=80, method=6)
    sizes[suffix] = (w, h)
    print(f"{file.name}: {w}x{h}, {file.stat().st_size // 1024} KB")

manifest_file = out / "manifest.json"
manifest = json.loads(manifest_file.read_text()) if manifest_file.exists() else {}
manifest[name] = list(sizes[""])
manifest_file.write_text(json.dumps(manifest, indent=1, sort_keys=True) + "\n")
