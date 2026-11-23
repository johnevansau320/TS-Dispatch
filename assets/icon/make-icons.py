"""Makes the app's icon files from assets/icon/ts-dispatch-icon-source.webp (run from the repo root: python assets/icon/make-icons.py).

- src/Dispatch/Assets/TSDispatch.ico: the full icon (with its "TS Dispatch" text) at 64-256 px; at 16-48 px the text cannot be
  read, so those sizes use the artwork without it (truck, radio, pin and road) on the same rounded dark tile.
- src/Dispatch/Assets/cb-radio.png: the CB radio cut out of the icon, for the window's load card.
- android/.../drawable-nodpi/ic_launcher_foreground.png: the artwork without text, inside the adaptive icon's safe zone.
"""
from PIL import Image, ImageDraw
import os

SRC = 'assets/icon/ts-dispatch-icon-source.webp'
NAVY = (29, 35, 48)          # the tile colour, sampled from the icon
src = Image.open(SRC).convert('RGBA')


def tile(art, size):
    """The artwork centred on a rounded navy tile like the full icon's."""
    t = Image.new('RGBA', (size, size), (0, 0, 0, 0))
    m = Image.new('L', (size, size), 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, size - 1, size - 1), radius=size * 0.2, fill=255)
    t.paste(Image.new('RGBA', (size, size), NAVY + (255,)), (0, 0), m)
    a = art.copy()
    a.thumbnail((int(size * 0.94), int(size * 0.94)), Image.LANCZOS)
    t.alpha_composite(a, ((size - a.width) // 2, (size - a.height) // 2))
    return t


def key_out_navy(im, tol=38):
    """Makes the dark tile colour transparent (soft edge), leaving the artwork."""
    px = im.load()
    for y in range(im.height):
        for x in range(im.width):
            r, g, b, a = px[x, y]
            d = max(abs(r - NAVY[0]), abs(g - NAVY[1]), abs(b - NAVY[2]))
            if d < tol:
                px[x, y] = (r, g, b, int(a * max(0, d - tol / 2) / (tol / 2)))
    return im


notext = key_out_navy(src.crop((95, 95, 1100, 925)))           # radio, truck, pin and road; the text starts lower
big = src.crop(src.getchannel('A').getbbox())

os.makedirs('src/Dispatch/Assets', exist_ok=True)
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
frames = [tile(notext, s) if s <= 48 else big.resize((s, s), Image.LANCZOS) for s in sizes]
frames[-1].save('src/Dispatch/Assets/TSDispatch.ico', sizes=[(s, s) for s in sizes], append_images=frames[:-1])

def radio_only(im):
    """Keeps the radio (neutral greys, silver, amber display): drops the bluish tile and the red of the truck behind it."""
    px = im.load()
    for y in range(im.height):
        for x in range(im.width):
            r, g, b, a = px[x, y]
            blue = b - r                      # the tile is slightly blue; the radio's greys are not
            display = 140 <= x <= 250 and 75 <= y <= 140                  # the amber "19" stays
            if (not display and r > 60 and r - max(g, b) > 25) or (x > 296 and y > 134):   # truck red and its glow on the cord
                a = 0
            elif max(r, g, b) < 110 and blue > 4:
                a = int(a * max(0.0, 1 - (blue - 4) / 8))
            px[x, y] = (r, g, b, a)
    return im


radio = radio_only(src.crop((100, 100, 470, 360)))
radio = radio.crop(radio.getchannel('A').getbbox())
radio.thumbnail((240, 240), Image.LANCZOS)
rp = radio.load()
for y in range(radio.height):                 # leftover edges of the truck: right of the cord and below the microphone
    for x in range(radio.width):
        if (x > 176 and y > 118) or (x > 200 and y > 88) or (x > 226 and y > 78):
            rp[x, y] = (0, 0, 0, 0)
            continue
        # the red glow of the truck on the cord's right, under the microphone and under the cord: strong red goes,
        # faintly warm pixels (the cord's and microphone's own edges) turn grey
        r, g, b, a = rp[x, y]
        if (x > 165 and y > 72) or y > 138:
            warm = r - max(g, b)
            if warm > 15:
                rp[x, y] = (r, g, b, 0)
            elif warm > 4:
                v = (r + g + b) // 3
                rp[x, y] = (v, v, v + 2, a)
radio.save('src/Dispatch/Assets/cb-radio.png')
import shutil
shutil.copyfile('src/Dispatch/Assets/cb-radio.png', 'android/app/src/main/res/drawable-nodpi/cb_radio.png')

# adaptive icon: 108 dp canvas (432 px at xxxhdpi); keep the art inside the central 66 dp
fg = Image.new('RGBA', (432, 432), (0, 0, 0, 0))
a = notext.copy()
a.thumbnail((270, 270), Image.LANCZOS)
fg.alpha_composite(a, ((432 - a.width) // 2, (432 - a.height) // 2))
d = 'android/app/src/main/res/drawable-nodpi'
os.makedirs(d, exist_ok=True)
fg.save(os.path.join(d, 'ic_launcher_foreground.png'))
# setup program artwork: the small picture top right of each page (55 px, 110 px for 200 % screens) and the tall one on
# the welcome and finish pages (164 x 314, 328 x 628), the icon on the tile colour
for w, h in ((55, 55), (110, 110)):
    im = Image.new('RGB', (w, h), (255, 255, 255))
    im.paste(big.resize((w, h), Image.LANCZOS), (0, 0), big.resize((w, h), Image.LANCZOS))
    im.save(f'installer/wizard-small-{w}.bmp')
for w, h in ((164, 314), (328, 628)):
    im = Image.new('RGBA', (w, h), NAVY + (255,))
    ic = big.resize((int(w * 0.85), int(w * 0.85)), Image.LANCZOS)
    im.alpha_composite(ic, ((w - ic.width) // 2, (h - ic.height) // 2))
    im.convert('RGB').save(f'installer/wizard-large-{w}.bmp')
for s in (16, 32, 48, 256):
    (tile(notext, s) if s <= 48 else big.resize((s, s), Image.LANCZOS)).save(f'{os.environ.get("ICON_PREVIEW", ".")}/preview-{s}.png')
print('ok', radio.size)
