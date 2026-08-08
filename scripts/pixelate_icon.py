#!/usr/bin/env python3
"""Pixelate a webp source image into a small pixel-art icon PNG."""
import sys
import os
from PIL import Image

def pixelate(src_path, dst_path, target=16, intermediate=None):
    img = Image.open(src_path)
    print(f"  Source: {img.mode} {img.size}")

    # Ensure RGBA for transparency-aware cropping
    if img.mode != "RGBA":
        img = img.convert("RGBA")

    # Crop to non-transparent bounding box
    bbox = img.getbbox()
    if bbox:
        img = img.crop(bbox)
        print(f"  Cropped to: {img.size} (bbox={bbox})")
    else:
        print(f"  No transparency, using full image")

    w, h = img.size

    # Determine intermediate size — shrink the longer side to ~target*2
    # then NEAREST down to target, keeping aspect ratio
    if intermediate is None:
        intermediate = target * 2

    scale = intermediate / max(w, h)
    iw, ih = max(1, int(round(w * scale))), max(1, int(round(h * scale)))
    img_small = img.resize((iw, ih), Image.NEAREST)

    # Final downscale to target (longest side = target)
    scale2 = target / max(iw, ih)
    fw, fh = max(1, int(round(iw * scale2))), max(1, int(round(ih * scale2)))
    img_final = img_small.resize((fw, fh), Image.NEAREST)

    print(f"  Intermediate: {iw}x{ih} -> Final: {fw}x{fh}")
    img_final.save(dst_path, "PNG")
    print(f"  Saved: {dst_path} ({os.path.getsize(dst_path)} bytes)")

if __name__ == "__main__":
    if len(sys.argv) < 3:
        print("Usage: pixelate_icon.py <src.webp> <dst.png> [target_size]")
        sys.exit(1)
    src = sys.argv[1]
    dst = sys.argv[2]
    target = int(sys.argv[3]) if len(sys.argv) > 3 else 16
    pixelate(src, dst, target)
