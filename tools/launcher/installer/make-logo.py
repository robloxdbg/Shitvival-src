# Writes mark.bmp (the big rotated mark on black) and wordmark.bmp (the wordmark on the footer colour), both 24-bit so no alpha is needed at run time.
import sys
from PIL import Image
brand = sys.argv[1]  # .../Site/brand
def comp(src, size, bg, out):
    im = Image.open(src).convert('RGBA')
    im = im.resize(size, Image.LANCZOS)
    base = Image.new('RGBA', size, bg + (255,))
    base.alpha_composite(im)
    base.convert('RGB').save(out, 'BMP')
    print(out, size)
comp(brand + '/mark.png', (508, 508), (0, 0, 0), 'mark.bmp')                    # drawn at 254 px, kept at 2x so it stays sharp when scaled
comp(brand + '/wordmark.png', (208, 44), (27, 28, 33), 'wordmark.bmp')          # drawn at 104x22
