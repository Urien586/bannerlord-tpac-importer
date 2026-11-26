import os, io, struct
from PIL import Image, ImageDraw
OUT = os.path.dirname(os.path.abspath(__file__))
os.makedirs(OUT, exist_ok=True)
BG, EDGE = "#1f2630", "#465468"
# (fill, points) on a 256 canvas: open bronze crate, steel arrow dropping in
T, RU, RL, B, LL, LU, C = (128,84),(204,120),(204,190),(128,230),(52,190),(52,120),(128,156)
SHAPES = [
    ("#2a1a0c", [T, RU, C, LU]),          # open top (interior)
    ("#e0a458", [LU, C, B, LL]),          # left face
    ("#a8642a", [C, RU, RL, B]),          # right face
    ("#eef2f6", [(112,24),(144,24),(144,84),(172,84),(128,136),(84,84),(112,84)]),  # arrow
]
svg = ['<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" width="256" height="256">',
       f'<rect x="8" y="8" width="240" height="240" rx="52" fill="{BG}" stroke="{EDGE}" stroke-width="6"/>']
for fill, pts in SHAPES:
    svg.append(f'<polygon fill="{fill}" points="{" ".join(f"{x},{y}" for x,y in pts)}"/>')
svg.append('</svg>')
open(os.path.join(OUT, "logo.svg"), "w", encoding="utf-8").write("\n".join(svg) + "\n")

def render(n):
    s = max(1024, n * 4); k = s / 256
    im = Image.new("RGBA", (s, s), (0, 0, 0, 0)); d = ImageDraw.Draw(im)
    d.rounded_rectangle([8*k, 8*k, 248*k, 248*k], radius=52*k, fill=BG, outline=EDGE, width=round(6*k))
    for fill, pts in SHAPES:
        d.polygon([(x*k, y*k) for x, y in pts], fill=fill)
    return im.resize((n, n), Image.LANCZOS)

sizes = [16, 24, 32, 48, 64, 128, 256]
pngs = []
for n in sizes:
    b = io.BytesIO(); render(n).save(b, "PNG"); pngs.append(b.getvalue())
render(256).save(os.path.join(OUT, "logo-256.png"))
# ICO written by hand so each size is its own crisp render (PNG-compressed entries)
off = 6 + 16 * len(sizes)
with open(os.path.join(OUT, "icon.ico"), "wb") as f:
    f.write(struct.pack("<HHH", 0, 1, len(sizes)))
    for n, p in zip(sizes, pngs):
        f.write(struct.pack("<BBBBHHII", n % 256, n % 256, 0, 0, 1, 32, len(p), off)); off += len(p)
    for p in pngs: f.write(p)
ico = Image.open(os.path.join(OUT, "icon.ico"))
got = sorted(ico.info["sizes"])
assert got == [(n, n) for n in sizes], got
print("ico sizes:", got, os.path.getsize(os.path.join(OUT, "icon.ico")), "bytes")
render(16).resize((128,128), Image.NEAREST).save("p16.png"); render(32).resize((128,128), Image.NEAREST).save("p32.png")
