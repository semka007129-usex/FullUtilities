"""Генерирует иконку приложения src/FullUtilities/Assets/app.ico (требуется Pillow)."""
from pathlib import Path
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "src" / "FullUtilities" / "Assets" / "app.ico"


def draw(size: int) -> Image.Image:
    s = 256
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((8, 8, s - 8, s - 8), radius=52, fill=(32, 34, 38, 255))
    pad, gap = 58, 16
    cell = (s - 2 * pad - gap) // 2
    colors = [(240, 240, 240, 255), (240, 240, 240, 255), (240, 240, 240, 255), (77, 163, 255, 255)]
    i = 0
    for r in range(2):
        for c in range(2):
            x = pad + c * (cell + gap)
            y = pad + r * (cell + gap)
            d.rounded_rectangle((x, y, x + cell, y + cell), radius=14, fill=colors[i])
            i += 1
    return img.resize((size, size), Image.LANCZOS)


if __name__ == "__main__":
    OUT.parent.mkdir(parents=True, exist_ok=True)
    big = draw(256)
    big.save(OUT, sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
    big.save(OUT.with_suffix(".png"))
    print(OUT)
