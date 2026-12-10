"""Pack equal-sized, numbered PNG frames into one lossless tutorial texture and a frame map."""
import argparse
import io
from pathlib import Path
import struct
import zlib

from PIL import Image


def pack(source, target, fps):
    def images():
        for file in sorted(source.glob("*.png")):
            with Image.open(file) as opened:
                yield opened.convert("RGBA")
    pack_frames(images(), target, fps)


def pack_frames(images, target, fps):
    tile = 24
    ids = {}
    frames = []
    size = None
    for image in images:
        if image.mode != "RGBA":
            image = image.convert("RGBA")
        if size is None:
            size = image.size
        if image.size != size or not 1 <= image.width <= 864 or not 1 <= image.height <= 432:
            raise ValueError(f"Unexpected tutorial frame size {image.size} in {target}")
        frame = []
        for y in range(0, image.height, tile):
            for x in range(0, image.width, tile):
                pixels = image.crop((x, y, x + tile, y + tile)).tobytes()
                frame.append(ids.setdefault(pixels, len(ids)))
        frames.append(frame)
    if not 1 <= len(frames) <= 1200 or not 1 <= fps <= 60 or len(ids) > 8192:
        raise ValueError(f"{target} exceeds playback limits ({len(frames)} frames, {len(ids)} tiles, {fps} fps)")
    # Replicate one edge pixel around each tile for linear texture sampling.
    stride = tile + 2
    columns = min(64, len(ids))
    rows = (len(ids) + columns - 1) // columns
    atlas = Image.new("RGBA", (columns * stride, rows * stride))
    for pixels, index in ids.items():
        bitmap = Image.frombytes("RGBA", (tile, tile), pixels)
        x, y = index % columns * stride, index // columns * stride
        atlas.paste(bitmap.resize((stride, stride), Image.Resampling.NEAREST), (x, y))
        atlas.paste(bitmap, (x + 1, y + 1))
        for edge, point in [((0, 0, 1, tile), (x, y + 1)),
                            ((tile - 1, 0, tile, tile), (x + stride - 1, y + 1)),
                            ((0, 0, tile, 1), (x + 1, y)),
                            ((0, tile - 1, tile, tile), (x + 1, y + stride - 1))]:
            atlas.paste(bitmap.crop(edge), point)
    data = io.BytesIO()
    data.write(struct.pack("<4s6i", b"PPT3", len(frames), fps, columns, rows, *size))
    for frame in frames:
        data.write(struct.pack(f"<{len(frame)}H", *frame))
    data.write(atlas.tobytes())
    target.write_bytes(zlib.compress(data.getvalue(), 9))
    print(f"{target.name}: {len(frames)} frames, {len(ids)} unique tiles")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("target", type=Path)
    parser.add_argument("--fps", type=int, default=20)
    args = parser.parse_args()
    pack(args.source, args.target, args.fps)
