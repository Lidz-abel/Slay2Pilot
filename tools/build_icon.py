"""Render the brand SVG directly into multi-size Windows ICO entries using librsvg."""
from pathlib import Path
import struct
import gi
gi.require_version("Rsvg", "2.0")
gi.require_version("GdkPixbuf", "2.0")
from gi.repository import GdkPixbuf

root = Path(__file__).resolve().parents[1]
icon = str(root / 'app/frontend/art/sigil.svg')
sizes = [16, 24, 32, 48, 64, 128, 256]
index, data = bytearray(), bytearray()
for size in sizes:
    raster = GdkPixbuf.Pixbuf.new_from_file_at_scale(icon, size, size, True)
    tile = GdkPixbuf.Pixbuf.new(GdkPixbuf.Colorspace.RGB, True, 8, size, size)
    tile.fill(0)
    raster.copy_area(0, 0, raster.get_width(), raster.get_height(), tile, (size-raster.get_width())//2, 0)
    _, payload = tile.save_to_bufferv("png", [], [])
    index.extend(struct.pack('<BBBBHHII',size%256,size%256,0,0,1,32,len(payload),6+16*len(sizes)+len(data)))
    data.extend(payload)
target = root / 'assets/branding/Slay2Pilot.ico'
target.parent.mkdir(exist_ok=True, parents=True)
target.write_bytes(struct.pack('<HHH',0,1,len(sizes))+index+data)
