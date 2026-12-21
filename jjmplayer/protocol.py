"""Colorlight 5A-series raw Ethernet frames.

Layouts follow the publicly reverse-engineered 5A-75B protocol used by
Falcon Player and later open-source senders. The packet type is the byte
at Ethernet offset 12. Payload bytes start at offset 13.
"""

from __future__ import annotations

from dataclasses import dataclass

DST_MAC = bytes((0x11, 0x22, 0x33, 0x44, 0x55, 0x66))
SRC_MAC = bytes((0x22, 0x22, 0x33, 0x44, 0x55, 0x66))

TYPE_SYNC = 0x01
TYPE_DISCOVER = 0x07
TYPE_RESPONSE = 0x08
TYPE_BRIGHTNESS = 0x0A
TYPE_PIXEL = 0x55

SYNC_SIZE = 112
DISCOVER_SIZE = 284
RESPONSE_MIN_SIZE = 100
BRIGHTNESS_SIZE = 77
PIXEL_HEADER_SIZE = 8
MAX_PIXELS_PER_PACKET = 497
MIN_FRAME_SIZE = 60

COLOR_ORDERS = ("RGB", "BGR", "GRB", "RBG", "GBR", "BRG")


def _blank(size: int, packet_type: int) -> bytearray:
    frame = bytearray(max(size, MIN_FRAME_SIZE))
    frame[0:6] = DST_MAC
    frame[6:12] = SRC_MAC
    frame[12] = packet_type
    return frame


def brightness_frame(level: int) -> bytes:
    level = _byte(level)
    frame = _blank(BRIGHTNESS_SIZE, TYPE_BRIGHTNESS)
    frame[13] = level
    frame[14] = level
    frame[15] = level
    frame[16] = 0xFF
    return bytes(frame)


def sync_frame(level: int) -> bytes:
    level = _byte(level)
    frame = _blank(SYNC_SIZE, TYPE_SYNC)
    frame[13] = 0x07  # sent from a PC network card
    frame[35] = level
    frame[36] = 0x05
    frame[38] = level
    frame[39] = level
    frame[40] = level
    return bytes(frame)


def discover_frame(card_index: int) -> bytes:
    frame = _blank(DISCOVER_SIZE, TYPE_DISCOVER)
    frame[16] = card_index & 0xFF
    return bytes(frame)


def pixel_frames(row: int, pixels: bytes, color_order: str = "RGB") -> list[bytes]:
    if len(pixels) % 3:
        raise ValueError("pixel row must be RGB triples")
    ordered = reorder_row(pixels, color_order)
    width = len(ordered) // 3
    frames: list[bytes] = []
    offset = 0
    while offset < width:
        count = min(MAX_PIXELS_PER_PACKET, width - offset)
        payload = ordered[offset * 3 : (offset + count) * 3]
        frame = _blank(13 + PIXEL_HEADER_SIZE + len(payload), TYPE_PIXEL)
        frame[13] = (row >> 8) & 0xFF
        frame[14] = row & 0xFF
        frame[15] = (offset >> 8) & 0xFF
        frame[16] = offset & 0xFF
        frame[17] = (count >> 8) & 0xFF
        frame[18] = count & 0xFF
        frame[19] = 0x08
        frame[20] = 0x88
        frame[21 : 21 + len(payload)] = payload
        frames.append(bytes(frame))
        offset += count
    return frames


def reorder_row(pixels: bytes, color_order: str) -> bytes:
    order = color_order.upper()
    if order not in COLOR_ORDERS:
        raise ValueError(f"unsupported color order: {color_order}")
    if order == "RGB":
        return pixels
    index = {"R": 0, "G": 1, "B": 2}
    a, b, c = (index[ch] for ch in order)
    out = bytearray(len(pixels))
    for i in range(0, len(pixels), 3):
        out[i] = pixels[i + a]
        out[i + 1] = pixels[i + b]
        out[i + 2] = pixels[i + c]
    return bytes(out)


@dataclass(frozen=True)
class ReceiverInfo:
    index: int
    model: int
    firmware_major: int
    firmware_minor: int
    width: int
    height: int
    uptime_ms: int
    packets: int

    @property
    def firmware(self) -> str:
        return f"{self.firmware_major}.{self.firmware_minor}"

    @property
    def label(self) -> str:
        family = "5A" if self.model == 0x05 else f"model 0x{self.model:02X}"
        return f"Card {self.index} · {family} · firmware {self.firmware}"


def parse_response(frame: bytes, fallback_index: int) -> ReceiverInfo | None:
    if len(frame) < 13 + 50:
        return None
    if frame[6:12] != DST_MAC or frame[12] != TYPE_RESPONSE:
        return None
    data = frame[13:]
    width = (data[21] << 8) | data[22]
    height = (data[23] << 8) | data[24]
    card_index = data[85] if len(data) > 85 else fallback_index
    return ReceiverInfo(
        index=card_index,
        model=data[0],
        firmware_major=data[2],
        firmware_minor=data[3],
        width=width,
        height=height,
        packets=int.from_bytes(data[38:42], "big") if len(data) >= 42 else 0,
        uptime_ms=int.from_bytes(data[46:50], "big") if len(data) >= 50 else 0,
    )


def _byte(value: int) -> int:
    return max(0, min(255, int(value)))
