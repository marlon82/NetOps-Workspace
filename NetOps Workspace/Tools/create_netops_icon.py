from pathlib import Path
from PIL import Image, ImageDraw

root = Path(__file__).resolve().parents[1] / "Resources"
root.mkdir(parents=True, exist_ok=True)
scale = 4
size = 256
im = Image.new("RGBA", (size * scale, size * scale), (0, 0, 0, 0))
d = ImageDraw.Draw(im)
S = lambda value: int(value * scale)

# Compact dark workspace tile with a subtle blue edge.
d.rounded_rectangle((S(10), S(10), S(246), S(246)), radius=S(52), fill="#111827", outline="#263A55", width=S(5))
d.rounded_rectangle((S(25), S(25), S(231), S(231)), radius=S(40), fill="#182130")

# Workspace / console frame.
d.rounded_rectangle((S(48), S(55), S(208), S(190)), radius=S(18), fill="#0D1420", outline="#3B82F6", width=S(8))
d.line((S(52), S(88), S(204), S(88)), fill="#263A55", width=S(5))
d.ellipse((S(65), S(68), S(75), S(78)), fill="#22D3EE")
d.ellipse((S(82), S(68), S(92), S(78)), fill="#3B82F6")
d.ellipse((S(99), S(68), S(109), S(78)), fill="#8B5CF6")

# Connected N-shaped NetOps path.
path = [(72, 158), (72, 112), (128, 158), (184, 112), (184, 158)]
d.line([(S(x), S(y)) for x, y in path], fill="#35B7FF", width=S(13), joint="curve")
for x, y, color in [(72,158,"#22D3EE"),(72,112,"#3B82F6"),(128,158,"#8B5CF6"),(184,112,"#3B82F6"),(184,158,"#22D3EE")]:
    d.ellipse((S(x-11), S(y-11), S(x+11), S(y+11)), fill="#0D1420", outline=color, width=S(7))

# Small stand keeps the workspace metaphor legible at medium sizes.
d.line((S(104), S(207), S(152), S(207)), fill="#53657D", width=S(7))
d.line((S(118), S(190), S(112), S(207)), fill="#53657D", width=S(6))
d.line((S(138), S(190), S(144), S(207)), fill="#53657D", width=S(6))

im = im.resize((256, 256), Image.Resampling.LANCZOS)
im.save(root / "netops-workspace.png")
im.save(root / "netops-workspace.ico", sizes=[(16,16),(20,20),(24,24),(32,32),(40,40),(48,48),(64,64),(128,128),(256,256)])
