"""Dai rendering di scena.py a tutti i file dell'icona. Uso: icone.py <cartella dei rendering>"""
import sys, pathlib
from PIL import Image, ImageDraw
d = pathlib.Path(sys.argv[1]); r = pathlib.Path(__file__).resolve().parent.parent
res = r / 'src/Android/Platforms/Android/Resources'
def salva(im, p): p.parent.mkdir(parents=True, exist_ok=True); im.save(p, optimize=True)
piena = Image.open(d / 'icona.png').convert('RGB'); logo = Image.open(d / 'logo.png').convert('RGBA')
# Il fondo viola della scena raffredda la moneta: si riporta all'arancione dell'icona.
px = logo.load()
for y in range(logo.height):
    for x in range(logo.width):
        a, b, c, t = px[x, y]
        f = min(1, max(0, (a - c) / 60))
        if t and f: px[x, y] = (a, int(b * (1 + .06 * f)), int(c * (1 - .42 * f)), t)
salva(Image.open(d / 'adattiva.png').convert('RGB'), res / 'drawable-xxxhdpi/icona_sfondo.png')
def taglia(n, raggio):
    k = 4; m = Image.new('L', (n * k, n * k), 0); ImageDraw.Draw(m).rounded_rectangle((0, 0, n * k - 1, n * k - 1), int(n * k * raggio), fill=255)
    a = piena.resize((n, n), Image.LANCZOS).convert('RGBA'); a.putalpha(m.resize((n, n), Image.LANCZOS)); return a
salva(taglia(192, .24), res / 'mipmap-xxxhdpi/icona.png')
salva(taglia(512, .24), r / 'docs/icona.png')
salva(logo.resize((444, 444), Image.LANCZOS), r / 'src/UI/wwwroot/img/logo.png')
# Avvio: Android ritaglia in un cerchio, il logo deve stare nei due terzi centrali.
q = Image.new('RGBA', (768, 768)); q.alpha_composite(logo.resize((470, 470), Image.LANCZOS), (149, 149)); salva(q, r / 'src/Android/Resources/Splash/avvio.png')
misure = [16, 20, 24, 32, 40, 48, 64, 128, 256]
im = [taglia(n, .22) for n in misure]; im[-1].save(r / 'src/Windows/icona.ico', append_images=im[:-1], sizes=[(n, n) for n in misure])
