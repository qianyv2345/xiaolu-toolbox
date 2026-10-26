"""Repack the approved artwork as native 32-bit DIB icon frames.

Run manually with Pillow when changing the source icon. The desktop build uses
the checked-in result; the Resolve plugin keeps its existing icon.
"""
from pathlib import Path
from PIL import Image

root = Path(__file__).resolve().parents[1]
with Image.open(root / 'assets/toolbox-icon.ico') as source:
    frames = [source.ico.getimage(size).convert('RGBA')
              for size in sorted(source.ico.sizes())]
    frames[-1].save(root / 'assets/toolbox-desktop.ico', format='ICO',
                    sizes=[frame.size for frame in frames],
                    append_images=frames[:-1], bitmap_format='bmp')
