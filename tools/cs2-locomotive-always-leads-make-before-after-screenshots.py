"""Makes the two before/after screenshots for Paradox Mods (1920 x 1080 JPG): the same view without the mod on top and
with the mod below, cropped from the PO's in-game screenshots (3440 x 1440).

Input:  assets/publication/screenshots/cs2-locomotive-always-leads-source-<subject>-<before|after>.jpg
Output: assets/publication/screenshots/cs2-locomotive-always-leads-before-after-<subject>.jpg

Usage: python tools/cs2-locomotive-always-leads-make-before-after-screenshots.py   (needs Pillow)
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont

SCREENSHOTS = Path(__file__).resolve().parent.parent / "assets" / "publication" / "screenshots"
NAME = "cs2-locomotive-always-leads"
WIDTH, HEIGHT, GAP = 1920, 1080, 8
FONT_BOLD = "C:/Windows/Fonts/segoeuib.ttf"
# Subject: left edge, top edge and width of the crop, measured on the source screenshots
CROPS = {"trams": (500, 478, 2200), "train": (1400, 480, 1800)}


def labelled_strip(subject: str, moment: str, height: int) -> Image.Image:
    left, top, width = CROPS[subject]
    source = Image.open(SCREENSHOTS / f"{NAME}-source-{subject}-{moment}.jpg").convert("RGB")
    strip = source.crop((left, top, left + width, top + round(width * height / WIDTH))).resize((WIDTH, height), Image.LANCZOS)
    font = ImageFont.truetype(FONT_BOLD, 76)
    text = moment.capitalize()
    shadow = Image.new("L", strip.size, 0)
    ImageDraw.Draw(shadow).text((47, 25), text, font=font, fill=255, stroke_width=4)
    strip.paste((0, 0, 0), mask=shadow.filter(ImageFilter.GaussianBlur(7)))
    ImageDraw.Draw(strip).text((44, 20), text, font=font, fill=(255, 255, 255))
    return strip


def main() -> None:
    height = (HEIGHT - GAP) // 2
    for subject in CROPS:
        picture = Image.new("RGB", (WIDTH, HEIGHT), (255, 255, 255))
        picture.paste(labelled_strip(subject, "before", height), (0, 0))
        picture.paste(labelled_strip(subject, "after", height), (0, height + GAP))
        output = SCREENSHOTS / f"{NAME}-before-after-{subject}.jpg"
        picture.save(output, quality=92)
        print(f"wrote {output.name}, {output.stat().st_size // 1024} KB")


if __name__ == "__main__":
    main()
