"""מצייר את האייקון של דיבורית: שפופרת לבנה עם גלי קול על רקע כחול-טורקיז."""
import os
from PIL import Image, ImageChops, ImageDraw, ImageFilter
S = 1024
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "app", "bridge")


def mask(paint):
    m = Image.new("L", (S * 2, S * 2), 0)
    paint(ImageDraw.Draw(m))
    return m.resize((S, S), Image.LANCZOS)


def handset(scale, dx, dy):
    z = 2
    def paint(d):
        c = S * z // 2
        r, t, top = 420 * z, 150 * z, 330 * z           # קשת הידית
        d.arc((c - r, top, c + r, top + 2 * r), 218, 322, fill=255, width=t)
        for x in (-1, 1):                               # האוזנייה והמיקרופון
            cx = c + x * 285 * z
            d.rounded_rectangle((cx - 105 * z, top + 95 * z, cx + 105 * z, top + 330 * z), 62 * z, fill=255)
    m = mask(paint).rotate(135, resample=Image.BICUBIC)
    n = round(S * scale)
    out = Image.new("L", (S, S), 0)
    out.paste(m.resize((n, n), Image.LANCZOS), ((S - n) // 2 + dx, (S - n) // 2 + dy))
    return out


def icon(waves=True):
    a, b = (45, 212, 191), (37, 84, 235)                # טורקיז -> כחול
    ramp = ImageChops.add(Image.linear_gradient("L").resize((S, S)), Image.linear_gradient("L").rotate(90).resize((S, S)), 2)
    body = Image.composite(Image.new("RGB", (S, S), b), Image.new("RGB", (S, S), a), ramp)
    shape = mask(lambda d: d.rounded_rectangle((40, 40, 2 * S - 40, 2 * S - 40), 480, fill=255))
    shine = mask(lambda d: d.ellipse((-600, -1500, 2 * S + 600, 900), fill=34))
    body.paste((255, 255, 255), mask=shine)
    phone = handset(.98, -20, 20) if waves else handset(1.1, 5, 5)
    ink = phone
    if waves:
        def arcs(d):
            cx, cy = 1060, 990
            for r in (230, 420):
                d.arc((cx - r, cy - r, cx + r, cy + r), -82, -8, fill=255, width=84)
                import math
                for g in (-82, -8):
                    x, y = cx + (r - 42) * math.cos(math.radians(g)), cy + (r - 42) * math.sin(math.radians(g))
                    d.ellipse((x - 42, y - 42, x + 42, y + 42), fill=255)
        ink = ImageChops.lighter(phone, mask(arcs))
    shade = Image.new("L", (S, S), 0)
    shade.paste(ink.point(lambda v: v * 70 // 255), (0, 16))
    body.paste((10, 30, 90), mask=shade.filter(ImageFilter.GaussianBlur(18)))
    body.paste((255, 255, 255), mask=ink)
    im = body.convert("RGBA")
    im.putalpha(shape)
    return im


if __name__ == "__main__":
    big, small = icon(), icon(False)
    sizes = [256, 128, 64, 48, 40, 32, 24, 20, 16]
    pics = [(big if n >= 48 else small).resize((n, n), Image.LANCZOS) for n in sizes]
    pics[0].save(os.path.join(OUT, "app.ico"), sizes=[(n, n) for n in sizes], append_images=pics[1:])
    pics[0].save(os.path.join(OUT, "logo.png"))
    sheet = Image.new("RGB", (760, 300), "#dff0d8")
    x = 10
    for p in pics:
        sheet.paste(p, (x, 20), p); x += p.width + 12
    sheet.save(os.path.join(OUT, "..", "..", "build", "icons.png"))
