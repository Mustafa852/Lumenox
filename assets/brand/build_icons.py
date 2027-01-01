"""Draws Lumenox.ico and Lumenox-icon.png from the two SVG files. Needs Microsoft Edge and Pillow.

python assets/brand/build_icons.py
"""
import pathlib
import subprocess
import tempfile

from PIL import Image

EDGE = r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
HERE = pathlib.Path(__file__).resolve().parent


def draw(svg, folder):
    """One large picture on a transparent ground; smaller ones are scaled down from it."""
    page = folder / (svg.stem + ".html")
    page.write_text(
        "<style>*{margin:0}svg{width:1024px;height:1024px;display:block}</style>" + svg.read_text("utf-8"), "utf-8")
    picture = folder / (svg.stem + ".png")
    subprocess.run(
        [EDGE, "--headless", "--disable-gpu", "--hide-scrollbars", "--default-background-color=00000000",
         f"--user-data-dir={folder / 'profile'}", "--window-size=1024,1024", f"--screenshot={picture}", page.as_uri()],
        check=True, capture_output=True, timeout=60)
    with Image.open(picture) as image:
        return image.convert("RGBA")


with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as name:
    large, small = (draw(HERE / file, pathlib.Path(name)) for file in ("Lumenox.svg", "Lumenox-small.svg"))

large.resize((512, 512), Image.LANCZOS).save(HERE / "Lumenox-icon.png", optimize=True)
frames = [(small if size <= 32 else large).resize((size, size), Image.LANCZOS) for size in (256, 128, 64, 48, 40, 32, 24, 20, 16)]
frames[0].save(HERE / "Lumenox.ico", sizes=[frame.size for frame in frames], append_images=frames[1:])
