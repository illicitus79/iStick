"""Generates Assets/iStick.ico and Assets/iStick.png. Run: python tools/make-icon.py"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

SS = 1024  # supersampled canvas
OUT = Path(__file__).resolve().parent.parent / "Assets"


def draw_icon() -> Image.Image:
    img = Image.new("RGBA", (SS, SS), (0, 0, 0, 0))

    # Soft drop shadow under the note.
    shadow = Image.new("RGBA", (SS, SS), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle((120, 150, 920, 950), 70, fill=(0, 0, 0, 90))
    img.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(26)))

    left, top, right, bottom = 90, 90, 910, 910
    fold = 230
    radius = 70

    # Note body with a cut bottom-right corner, built from a mask.
    mask = Image.new("L", (SS, SS), 0)
    md = ImageDraw.Draw(mask)
    md.rounded_rectangle((left, top, right, bottom), radius, fill=255)
    md.polygon([(right, bottom - fold), (right, bottom), (right - fold, bottom)], fill=0)

    body = Image.new("RGBA", (SS, SS), (255, 244, 150, 255))
    bd = ImageDraw.Draw(body)
    # Header strip.
    bd.rectangle((0, 0, SS, top + 150), fill=(247, 205, 64, 255))
    bd.rectangle((0, top + 150, SS, top + 166), fill=(226, 180, 40, 255))
    # Text lines.
    for i, width in enumerate((520, 560, 380)):
        y = 440 + i * 120
        bd.rounded_rectangle((190, y, 190 + width, y + 46), 23, fill=(120, 96, 20, 235))
    img.paste(body, (0, 0), mask)

    # Folded corner flap.
    d = ImageDraw.Draw(img)
    d.polygon(
        [(right - fold, bottom), (right, bottom - fold), (right - fold, bottom - fold)],
        fill=(226, 180, 40, 255),
    )
    d.line([(right - fold, bottom), (right, bottom - fold)], fill=(190, 148, 24, 255), width=6)

    # Push pin in the header.
    cx, cy = SS // 2, top + 78
    d.ellipse((cx - 50, cy - 50, cx + 50, cy + 50), fill=(214, 60, 52, 255))
    d.ellipse((cx - 28, cy - 34, cx - 4, cy - 10), fill=(250, 150, 140, 255))
    return img


def main() -> None:
    OUT.mkdir(exist_ok=True)
    base = draw_icon()
    base.resize((256, 256), Image.LANCZOS).save(OUT / "iStick.png")
    sizes = [(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)]
    base.resize((256, 256), Image.LANCZOS).save(OUT / "iStick.ico", sizes=sizes)
    print("Wrote", OUT / "iStick.ico")


if __name__ == "__main__":
    main()
