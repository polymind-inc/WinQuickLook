"""Regenerate WinQuickLook artwork from the vector source in eng/Icon.svg.

Usage: python eng/Build-Icons.py
See CONTRIBUTING.md for the renderer versions.
"""

import argparse
from io import BytesIO
from pathlib import Path

from PIL import Image
from resvg_py import svg_to_bytes


def read_artwork(source: Path) -> Image.Image:
    # Render the gradients and blurred shadows once before resizing for each asset.
    png = svg_to_bytes(svg_path=str(source), width=2048, skip_system_fonts=True)
    with Image.open(BytesIO(png)) as bitmap:
        image = bitmap.convert("RGBA")

    alpha = image.getchannel("A")
    bounds = alpha.getbbox()
    if bounds is None or alpha.getextrema()[0] != 0:
        raise ValueError("The SVG must contain artwork on a transparent background.")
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
        for name, base_size in (
            ("Square44x44Logo", 44),
            ("Square150x150Logo", 150),
            ("StoreLogo", 50),
        ):
            size = (base_size * scale + 50) // 100
            render_icon(artwork, size, 0.125).save(assets / f"{name}.scale-{scale}.png")

    # Supply exact frames for both common desktop sizes and higher DPI.
    frames = [render_icon(artwork, size, 0.04) for size in (16, 20, 24, 32, 40, 48, 64, 96, 256)]
    frames[-1].save(project / "Icon.ico", sizes=[frame.size for frame in frames], append_images=frames[:-1])
    render_icon(artwork, 256, 0.125).save(root / "docs" / "icon.png")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, nargs="?", default=Path(__file__).with_name("Icon.svg"),
                        help="Transparent SVG artwork (default: eng/Icon.svg)")
    build_icons(parser.parse_args().source)
