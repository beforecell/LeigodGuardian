from PIL import Image, ImageDraw
from pathlib import Path

size = 256
image = Image.new("RGBA", (size, size))
draw = ImageDraw.Draw(image)
draw.rounded_rectangle((12, 12, 244, 244), radius=51, fill="#1d56d4")
shield = [(127, 47), (194, 72), (188, 132), (180, 152),
          (164, 175), (144, 192), (127, 204), (107, 192),
          (87, 175), (72, 152), (64, 132), (60, 72)]
draw.polygon(shield, fill="#f5f9ff")
draw.rounded_rectangle((101, 92, 120, 151), radius=5, fill="#1d56d4")
draw.rounded_rectangle((134, 92, 153, 151), radius=5, fill="#1d56d4")
image.save(Path("src") / "Guardian.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])