"""Author a PawPrints tutorial frame with the approved Mouse over point cursor.

Uses Pillow and resvg-py at authoring time. Coordinates identify the cursor tip.
"""

from functools import lru_cache
from io import BytesIO

from PIL import Image, ImageDraw
from resvg_py import svg_to_bytes


# The straight upper edge meets the upper-right body curve at its tangent.
# The tip (9, 4.62034681) is two units inside the viewBox on each axis.
def cursor_svg(button=None):
    if button not in (None, "left", "right"):
        raise ValueError("Expected left, right, or None")
    left = "#ffcd78" if button == "left" else "#adc1c9"
    right = "#60ffe5" if button == "right" else "#adc1c9"
    outline = ("M9 4.62034681 L21.76522996 8.67968994 "
               "C25.70053078 9.9311156 28 13.54487928 28 18.5 V23 "
               "C28 29 24.6 32.5 18.5 32.5 C12.6 32.5 9 28.8 9 23 Z")
    return f"""<svg xmlns="http://www.w3.org/2000/svg" width="34" height="36" viewBox="7 2.62034681 34 36">
      <path d="{outline}" fill="#f4f3e5" stroke="#102433" stroke-width="3" stroke-linejoin="miter"/>
      <path d="{outline}" fill="#f4f3e5" stroke="#f4f3e5" stroke-width="1.4" stroke-linejoin="miter"/>
      <path d="M18.5 8.2 C24.4 8.2 28 12.3 28 18.5 V23 C28 29 24.6 32.5 18.5 32.5 C12.6 32.5 9 28.8 9 23 V18.5 C9 12.3 12.8 8.2 18.5 8.2 Z" fill="#263c48"/>
      <path d="M9 18.5 C9 12.3 12.8 8.2 18.5 8.2 C19.68464318 8.2 20.77656092 8.36529319 21.76522996 8.67968994" fill="none" stroke="#8e9e9f" stroke-width=".55"/>
      <g stroke="#263c48" stroke-width=".75">
        <path d="M17.9 9.4 V19 H10.2 V18.4 Q10.2 10.2 17.9 9.4 Z" fill="{left}"/>
        <path d="M19.1 9.4 Q26.7 10 26.8 18.4 V19 H19.1 Z" fill="{right}"/>
      </g>
    </svg>"""


@lru_cache
def cursor_sprite(button, density=1):
    pixels = svg_to_bytes(svg_string=cursor_svg(button), zoom=4)
    with Image.open(BytesIO(pixels)) as image:
        return image.convert("RGBA").resize((30 * density, 32 * density), Image.Resampling.LANCZOS)


def draw_pointer(frame, x, y, button, density=1):
    sprite = cursor_sprite(button, density)
    frame.paste(sprite, (round((x - 2 * 30 / 34) * density), round((y - 2 * 32 / 36) * density)), sprite)


def draw_mouse(frame, x, y, button, font):
    draw_pointer(frame, x, y, button)
    if button:
        color = "#ffcd78" if button == "left" else "#60ffe5"
        ImageDraw.Draw(frame).text((426, 18), button.capitalize() + " click",
                                   font=font, fill=color, anchor="rm")
