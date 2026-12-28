#!/usr/bin/env python3
"""Resize and recompress oversized static WebP assets in ear-web/res/.

Preserves transparency and aspect ratio, never upscales smaller images,
skips animated WebP files, and only overwrites a file when the result is smaller.
Idempotent via a marker file inside ear-web/.
"""

from __future__ import annotations

import argparse
import os
import sys
from pathlib import Path

from PIL import Image


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "ear_web_dir",
        nargs="?",
        default="ear-web",
        help="Path to the fetched ear-web directory (default: ear-web)",
    )
    parser.add_argument(
        "--max-dim",
        type=int,
        default=512,
        help="Maximum width or height in pixels (default: 512)",
    )
    parser.add_argument(
        "--quality",
        type=int,
        default=82,
        help="Lossy WebP quality 1-100 (default: 82)",
    )
    parser.add_argument(
        "--method",
        type=int,
        default=4,
        help="WebP encoder method 0-6 (default: 4)",
    )
    parser.add_argument(
        "--force",
        action="store_true",
        help="Re-run even if the optimization marker file exists",
    )
    return parser.parse_args()


def optimize_webp(path: Path, max_dim: int, quality: int, method: int) -> tuple[int, int, str]:
    original_size = path.stat().st_size
    with Image.open(path) as im:
        if getattr(im, "is_animated", False):
            return original_size, original_size, "animated"

        has_alpha = im.mode in ("RGBA", "LA", "PA") or (
            im.mode == "P" and "transparency" in im.info
        )
        work = im.convert("RGBA" if has_alpha else "RGB")
        if max(work.size) > max_dim:
            work.thumbnail((max_dim, max_dim), Image.Resampling.LANCZOS)

        tmp_path = path.with_suffix(".webp.tmp")
        try:
            work.save(tmp_path, format="WEBP", quality=quality, method=method)
            new_size = tmp_path.stat().st_size
            if new_size < original_size:
                os.replace(tmp_path, path)
                return original_size, new_size, "optimized"
            tmp_path.unlink(missing_ok=True)
            return original_size, original_size, "kept"
        except Exception:
            tmp_path.unlink(missing_ok=True)
            raise


def main() -> int:
    args = parse_args()
    ear_web_dir = Path(args.ear_web_dir)
    res_dir = ear_web_dir / "res"
    if not res_dir.is_dir():
        print(f"error: directory not found: {res_dir}", file=sys.stderr)
        return 1

    marker = ear_web_dir / f".optimized-{args.max_dim}-q{args.quality}"
    if marker.exists() and not args.force:
        print(f"ear-web assets already optimized ({marker.name}); skipping.")
        return 0

    webp_files = sorted(res_dir.rglob("*.webp"))
    before_total = 0
    after_total = 0
    optimized_count = 0
    skipped_animated = 0

    for path in webp_files:
        orig, after, status = optimize_webp(path, args.max_dim, args.quality, args.method)
        before_total += orig
        after_total += after
        if status == "optimized":
            optimized_count += 1
        elif status == "animated":
            skipped_animated += 1

    marker.write_text(
        f"max_dim={args.max_dim} quality={args.quality} method={args.method}\n",
        encoding="utf-8",
    )

    before_mb = before_total / (1024 * 1024)
    after_mb = after_total / (1024 * 1024)
    saved_pct = (1.0 - after_total / before_total) * 100.0 if before_total else 0.0
    print(
        f"Optimized {optimized_count}/{len(webp_files)} WebP files "
        f"(skipped {skipped_animated} animated): "
        f"{before_mb:.2f} MB -> {after_mb:.2f} MB ({saved_pct:.1f}% saved)"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
