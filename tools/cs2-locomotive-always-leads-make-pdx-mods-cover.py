"""Makes the Paradox Mods cover: a 1080 x 1080 JPG cropped from the PO's in-game screenshot, with an arrow in the
direction of travel above the locomotive and the name of the mod at the bottom (style of the PO's other packages).
Paradox Mods took only JPG covers for those packages; a PNG upload failed.

Input:  assets/publication/screenshots/cs2-locomotive-always-leads-taurus-side-view-01.jpg (3440 x 1440)
Output: assets/publication/cs2-locomotive-always-leads-pdx-mods-cover.jpg

Usage: python tools/cs2-locomotive-always-leads-make-pdx-mods-cover.py   (needs Pillow)
"""
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

REPO = Path(__file__).resolve().parent.parent
PUBLICATION = REPO / "assets" / "publication"
SOURCE = PUBLICATION / "screenshots" / "cs2-locomotive-always-leads-taurus-side-view-01.jpg"
OUTPUT = PUBLICATION / "cs2-locomotive-always-leads-pdx-mods-cover.jpg"
CROP = (1730, 240, 2930, 1440)  # square around the locomotive, measured on the source screenshot
SIZE = 1080
TITLE = ("Locomotive", "Always Leads")
TITLE_TOP = 790  # first row of the title band, below the track
TITLE_WIDTH = 0.72
FONT_BOLD = "C:/Windows/Fonts/segoeuib.ttf"
# Arrow: tail (faded out) to tip, in pixels of the cover
ARROW_TAIL_X, ARROW_TIP_X, ARROW_Y = 330, 890, 300
ARROW_COLOUR = (255, 205, 40)  # the yellow of the locomotive
SCALE = 4  # drawn larger and scaled down, for smooth edges


def vertical_shade(size: int, top: int, strength: int) -> Image.Image:
    ramp = Image.new("L", (1, size), 0)
    for y in range(top, size):
        ramp.putpixel((0, y), int(strength * ((y - top) / (size - top)) ** 0.8))
    shade = Image.new("RGBA", (size, size), (0, 0, 0, 255))
    shade.putalpha(ramp.resize((size, size)))
    return shade


def arrow_mask(grow: int) -> Image.Image:
    """The arrow as a mask: a shaft that widens towards the head; `grow` makes it thicker, for the outline."""
    mask = Image.new("L", (SIZE * SCALE, SIZE * SCALE), 0)
    neck = ARROW_TIP_X - 112
    points = [(ARROW_TAIL_X, ARROW_Y - 10), (neck, ARROW_Y - 25), (neck - 16, ARROW_Y - 74), (ARROW_TIP_X, ARROW_Y),
              (neck - 16, ARROW_Y + 74), (neck, ARROW_Y + 25), (ARROW_TAIL_X, ARROW_Y + 10)]
    points = [(x * SCALE, y * SCALE) for x, y in points]
    draw = ImageDraw.Draw(mask)
    draw.polygon(points, fill=255)
    radius = (6 + grow) * SCALE  # rounded corners
    draw.line(points + points[:2], fill=255, width=2 * radius, joint="curve")
    for x, y in points:
        draw.ellipse((x - radius, y - radius, x + radius, y + radius), fill=255)
    mask = mask.resize((SIZE, SIZE), Image.LANCZOS)
    fade = Image.new("L", (SIZE, 1), 255)
    for x in range(SIZE):
        fade.putpixel((x, 0), max(0, min(255, int(255 * (x - ARROW_TAIL_X + 10) / 330))))
    return ImageChops.multiply(mask, fade.resize((SIZE, SIZE)))


def paint(image: Image.Image, mask: Image.Image, colour: tuple) -> Image.Image:
    layer = Image.new("RGBA", image.size, colour + (255,))
    layer.putalpha(mask)
    return Image.alpha_composite(image, layer)


def main() -> None:
    im = Image.open(SOURCE).convert("RGBA").crop(CROP).resize((SIZE, SIZE), Image.LANCZOS)
    im = Image.alpha_composite(im, vertical_shade(SIZE, TITLE_TOP - 25, 190))

    outline = arrow_mask(7)
    shadow = ImageChops.offset(outline, 4, 7).filter(ImageFilter.GaussianBlur(9)).point(lambda v: int(v * 0.6))
    im = paint(im, shadow, (0, 0, 0))
    im = paint(im, outline, (255, 255, 255))
    im = paint(im, arrow_mask(0), ARROW_COLOUR)

    text = Image.new("L", (SIZE, SIZE), 0)
    draw = ImageDraw.Draw(text)
    probe = ImageFont.truetype(FONT_BOLD, 100)
    size = int(100 * TITLE_WIDTH * SIZE / max(draw.textlength(line, font=probe) for line in TITLE))
    font = ImageFont.truetype(FONT_BOLD, size)
    line_height = (SIZE - TITLE_TOP - 45) // len(TITLE)
    for i, line in enumerate(TITLE):
        draw.text((SIZE // 2, TITLE_TOP + int((i + 0.5) * line_height)), line, font=font, fill=255, anchor="mm")
    im = paint(im, ImageChops.offset(text, 3, 4).filter(ImageFilter.GaussianBlur(5)), (0, 0, 0))
    im = paint(im, text, (255, 255, 255))
    im.convert("RGB").save(OUTPUT, quality=92)
    print(f"wrote {OUTPUT.relative_to(REPO)}")


if __name__ == "__main__":
    main()
