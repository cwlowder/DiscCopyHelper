"""Draws app.ico (a disc with a photo in front). Run after changing the design."""
from pathlib import Path
from PIL import Image, ImageDraw

S = 1024
im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(im)

# disc
box = [40, 40, 860, 860]
d.ellipse(box, fill=(196, 206, 220), outline=(70, 82, 104), width=26)
for start, color in ((200, (150, 205, 255)), (235, (190, 170, 250)), (20, (255, 214, 150)), (55, (170, 232, 190))):
    d.pieslice([70, 70, 830, 830], start, start + 35, fill=color)
d.ellipse([330, 330, 570, 570], fill=(235, 240, 246), outline=(70, 82, 104), width=20)
d.ellipse([405, 405, 495, 495], fill=(70, 82, 104))

# photo
d.rounded_rectangle([370, 450, 990, 960], 40, fill=(255, 255, 255), outline=(40, 52, 76), width=26)
d.rectangle([425, 505, 935, 905], fill=(92, 170, 245))
d.ellipse([780, 550, 875, 645], fill=(255, 208, 40))
d.polygon([(425, 905), (600, 650), (775, 905)], fill=(40, 140, 80))
d.polygon([(590, 905), (770, 715), (935, 880), (935, 905)], fill=(62, 172, 98))

sizes = [256, 128, 64, 48, 32, 24, 16]
out = Path(__file__).with_name("app.ico")
im.resize((256, 256), Image.LANCZOS).save(out, sizes=[(n, n) for n in sizes])
im.resize((144, 144), Image.LANCZOS).save(out.with_name("logo.png"))
