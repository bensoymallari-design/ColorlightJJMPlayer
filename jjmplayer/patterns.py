"""Test patterns drawn into an RGB framebuffer."""

from __future__ import annotations


def solid(width: int, height: int, color: tuple[int, int, int]) -> bytes:
    return bytes(color) * (width * height)


def bars(width: int, height: int) -> bytes:
    colors = (
        (255, 255, 255),
        (255, 255, 0),
        (0, 255, 255),
        (0, 255, 0),
        (255, 0, 255),
        (255, 0, 0),
        (0, 0, 255),
        (0, 0, 0),
    )
    row = bytearray()
    for x in range(width):
        row.extend(colors[min(len(colors) - 1, x * len(colors) // max(1, width))])
    return bytes(row) * height


def grid(width: int, height: int) -> bytes:
    frame = bytearray(width * height * 3)
    for y in range(height):
        for x in range(width):
            on = x % 16 == 0 or y % 16 == 0 or x == width - 1 or y == height - 1
            if x == 0 or y == 0:
                color = (255, 180, 40)
            elif on:
                color = (40, 90, 140)
            else:
                color = (8, 10, 14)
            i = (y * width + x) * 3
            frame[i : i + 3] = bytes(color)
    return bytes(frame)


def gradient(width: int, height: int) -> bytes:
    frame = bytearray(width * height * 3)
    for y in range(height):
        for x in range(width):
            i = (y * width + x) * 3
            frame[i] = int(255 * x / max(1, width - 1))
            frame[i + 1] = int(255 * y / max(1, height - 1))
            frame[i + 2] = 128
    return bytes(frame)


def checker(width: int, height: int) -> bytes:
    frame = bytearray(width * height * 3)
    for y in range(height):
        for x in range(width):
            on = ((x // 8) + (y // 8)) % 2 == 0
            color = (230, 230, 230) if on else (20, 20, 20)
            i = (y * width + x) * 3
            frame[i : i + 3] = bytes(color)
    return bytes(frame)


PATTERNS = {
    "black": lambda w, h: solid(w, h, (0, 0, 0)),
    "white": lambda w, h: solid(w, h, (255, 255, 255)),
    "red": lambda w, h: solid(w, h, (255, 0, 0)),
    "green": lambda w, h: solid(w, h, (0, 255, 0)),
    "blue": lambda w, h: solid(w, h, (0, 0, 255)),
    "bars": bars,
    "grid": grid,
    "gradient": gradient,
    "checker": checker,
}
