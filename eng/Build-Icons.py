"""Regenerate WinQuickLook artwork from the source PDF.

Usage: python eng/Build-Icons.py path/to/source.pdf
See README.md for the source checksum and renderer versions.
"""

import argparse
from pathlib import Path

from PIL import Image
from pypdfium2 import PdfDocument


def read_artwork(source: Path) -> Image.Image:
    with PdfDocument(source) as document:
        if len(document) != 1:
            raise ValueError("The icon source must contain exactly one page.")

        page = document[0]
        try:
            scale = 1536 / max(page.get_size())
            bitmap = page.render(scale=scale, fill_color=(0, 0, 0, 0))
            try:
                image = bitmap.to_pil().convert("RGBA")
            finally:
                bitmap.close()
        finally:
            page.close()

    alpha = image.getchannel("A")
    bounds = alpha.getbbox()
    if bounds is None or alpha.getextrema()[0] != 0:
        raise ValueError("The icon source must contain artwork on a transparent page.")
    return image.crop(bounds)


def render_icon(artwork: Image.Image, size: int, margin: float) -> Image.Image:
    padding = max(1, round(size * margin))
    inner_size = size - 2 * padding
    scale = inner_size / max(artwork.size)
    width, height = (round(side * scale) for side in artwork.size)
    resized = artwork.resize((width, height), Image.Resampling.LANCZOS)
    icon = Image.new("RGBA", (size, size))
    icon.alpha_composite(resized, ((size - width) // 2, (size - height) // 2))
    return icon


def build_icons(source: Path) -> None:
    artwork = read_artwork(source)
    root = Path(__file__).resolve().parent.parent
    project = root / "src" / "WinQuickLook"
    assets = project / "Assets"

    # Allow room for the system plate on fallback icons. Unplated artwork
    # already has a transparent border, including at the smallest sizes.
    for size in (16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256):
        render_icon(artwork, size, 0.125).save(assets / f"Square44x44Logo.targetsize-{size}.png")
        unplated = render_icon(artwork, size, 0.04)
        for form in ("unplated", "lightunplated"):
            unplated.save(assets / f"Square44x44Logo.altform-{form}_targetsize-{size}.png")

    for scale in (100, 125, 150, 200, 400):
        for name, base_size, margin in (
            ("Square44x44Logo", 44, 0.125),
            ("Square150x150Logo", 150, 0.125),
            ("StoreLogo", 50, 0.04),
        ):
            size = (base_size * scale + 50) // 100
            render_icon(artwork, size, margin).save(assets / f"{name}.scale-{scale}.png")

    # Supply exact frames for both common desktop sizes and higher DPI.
    frames = [render_icon(artwork, size, 0.04) for size in (16, 20, 24, 32, 40, 48, 64, 96, 256)]
    frames[-1].save(project / "Icon.ico", sizes=[frame.size for frame in frames], append_images=frames[:-1])
    render_icon(artwork, 256, 0.125).save(root / "docs" / "icon.png")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Single-page PDF with transparent icon artwork")
    build_icons(parser.parse_args().source)
