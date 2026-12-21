"""Discovery and continuous frame output for one Ethernet link."""

from __future__ import annotations

import threading
import time
from dataclasses import dataclass, field

from . import protocol
from .media import VideoDecoder, fit_image
from .patterns import PATTERNS
from .transport import FrameLink, TransportError, open_link, privilege_hint


@dataclass
class CardState:
    index: int
    model: int
    firmware_major: int
    firmware_minor: int
    width: int
    height: int
    uptime_ms: int = 0
    packets: int = 0

    def as_dict(self) -> dict:
        family = "5A" if self.model == 0x05 else f"0x{self.model:02X}"
        return {
            "index": self.index,
            "model": family,
            "firmware": f"{self.firmware_major}.{self.firmware_minor}",
            "firmware_major": self.firmware_major,
            "width": self.width,
            "height": self.height,
            "uptime_ms": self.uptime_ms,
            "packets": self.packets,
            "label": f"Card {self.index} · {family} · firmware {self.firmware_major}.{self.firmware_minor} · {self.width}×{self.height}",
        }


@dataclass
class PlayerStatus:
    connected: bool = False
    simulating: bool = False
    iface: str = ""
    width: int = 128
    height: int = 64
    brightness: int = 180
    color_order: str = "RGB"
    fps: int = 20
    duplicate: bool = True
    source: str = "Idle"
    sending: bool = False
    frames_sent: int = 0
    last_error: str = ""
    cards: list[dict] = field(default_factory=list)
    privilege_hint: str = ""


class SimulatedLink(FrameLink):
    """Records frames so the desktop UI can be used without a receiving card."""

    def __init__(self) -> None:
        self.sent = 0
        self.last_frame = b""

    def send(self, frame: bytes) -> None:
        self.sent += 1
        self.last_frame = frame

    def recv(self, timeout: float) -> bytes | None:
        time.sleep(min(timeout, 0.01))
        return None

    def close(self) -> None:
        return None


class PlayerEngine:
    def __init__(self) -> None:
        self._lock = threading.Lock()
        self._link: FrameLink | None = None
        self._stop = threading.Event()
        self._thread: threading.Thread | None = None
        self._video: VideoDecoder | None = None
        self._frame = protocol_blank(128, 64)
        self.status = PlayerStatus(privilege_hint=privilege_hint())

    def snapshot(self) -> dict:
        with self._lock:
            status = self.status
            return {
                "connected": status.connected,
                "simulating": status.simulating,
                "iface": status.iface,
                "width": status.width,
                "height": status.height,
                "brightness": status.brightness,
                "color_order": status.color_order,
                "fps": status.fps,
                "duplicate": status.duplicate,
                "source": status.source,
                "sending": status.sending,
                "frames_sent": status.frames_sent,
                "last_error": status.last_error,
                "cards": list(status.cards),
                "privilege_hint": status.privilege_hint,
            }

    def preview_rgb(self) -> tuple[int, int, bytes]:
        with self._lock:
            return self.status.width, self.status.height, self._frame

    def discover(self, iface: str, simulate: bool = False) -> list[dict]:
        cards: list[CardState] = []
        if simulate:
            cards = [
                CardState(
                    index=0,
                    model=0x05,
                    firmware_major=10,
                    firmware_minor=16,
                    width=128,
                    height=64,
                )
            ]
            link: FrameLink = SimulatedLink()
        else:
            if not iface:
                raise TransportError("Choose the Ethernet port that is cabled to the receiving card.")
            link = open_link(iface)
            try:
                cards = _probe(link)
            except Exception:
                link.close()
                raise
        self.stop_output()
        self._close_link()
        with self._lock:
            self._link = link
            self.status.connected = True
            self.status.simulating = simulate
            self.status.iface = "simulation" if simulate else iface
            self.status.cards = [card.as_dict() for card in cards]
            self.status.last_error = ""
            if cards:
                width = max(card.width for card in cards) or self.status.width
                height = max(card.height for card in cards) or self.status.height
                if 0 < width <= 2048 and 0 < height <= 2048:
                    self._resize_locked(width, height)
                if not simulate:
                    self.status.duplicate = any(card.firmware_major >= 13 for card in cards)
            if simulate:
                self.status.source = "Practice card ready"
            elif cards:
                self.status.source = "Card found"
            else:
                self.status.source = "No card answered"
        return [card.as_dict() for card in cards]

    def configure(
        self,
        width: int | None = None,
        height: int | None = None,
        brightness: int | None = None,
        color_order: str | None = None,
        fps: int | None = None,
        duplicate: bool | None = None,
    ) -> None:
        with self._lock:
            if width is not None or height is not None:
                self._resize_locked(width or self.status.width, height or self.status.height)
            if brightness is not None:
                self.status.brightness = max(0, min(255, int(brightness)))
            if color_order is not None:
                order = color_order.upper()
                if order not in protocol.COLOR_ORDERS:
                    raise ValueError("Unknown color order")
                self.status.color_order = order
            if fps is not None:
                self.status.fps = max(1, min(60, int(fps)))
            if duplicate is not None:
                self.status.duplicate = bool(duplicate)

    def show_pattern(self, name: str) -> None:
        if name not in PATTERNS:
            raise ValueError(f"Unknown pattern: {name}")
        with self._lock:
            self._close_video_locked()
            self._frame = PATTERNS[name](self.status.width, self.status.height)
            self.status.source = f"Pattern · {name}"
        self._ensure_output()

    def show_image(self, path: str, mode: str = "contain") -> None:
        with self._lock:
            width, height = self.status.width, self.status.height
        frame = fit_image(path, width, height, mode)
        with self._lock:
            self._close_video_locked()
            self._frame = frame
            self.status.source = "Image"
        self._ensure_output()

    def show_video(self, path: str, loop: bool = True, mode: str = "contain") -> None:
        with self._lock:
            width, height, fps = self.status.width, self.status.height, self.status.fps
            self._close_video_locked()
            self._video = VideoDecoder(path, width, height, fps, loop, mode)
            self.status.source = "Video"
        self._ensure_output()

    def set_brightness(self, level: int) -> None:
        self.configure(brightness=level)
        if self.status.sending:
            self._send_brightness()

    def blank(self) -> None:
        self.show_pattern("black")

    def stop_output(self) -> None:
        self._stop.set()
        thread = self._thread
        if thread and thread.is_alive() and thread is not threading.current_thread():
            thread.join(timeout=2)
        with self._lock:
            self._close_video_locked()
            self.status.sending = False
            if self.status.source != "Idle":
                self.status.source = "Stopped"
        self._thread = None
        self._stop = threading.Event()

    def disconnect(self) -> None:
        self.stop_output()
        self._close_link()
        with self._lock:
            self.status.connected = False
            self.status.simulating = False
            self.status.iface = ""
            self.status.cards = []
            self.status.source = "Idle"
            self.status.frames_sent = 0

    def _ensure_output(self) -> None:
        with self._lock:
            if not self.status.connected or self._link is None:
                raise TransportError("Discover a receiving card, or start practice mode, before sending pixels.")
            if self._thread and self._thread.is_alive():
                self.status.sending = True
                return
            self._stop.clear()
            self.status.sending = True
            self.status.last_error = ""
            self._thread = threading.Thread(target=self._run, name="colorlight-output", daemon=True)
            self._thread.start()

    def _run(self) -> None:
        while not self._stop.is_set():
            started = time.monotonic()
            try:
                self._tick()
            except Exception as exc:  # noqa: BLE001 - surface sender failures to the UI
                with self._lock:
                    self.status.last_error = str(exc)
                    self.status.sending = False
                break
            with self._lock:
                fps = self.status.fps
            delay = max(0.0, (1.0 / fps) - (time.monotonic() - started))
            self._stop.wait(delay)

    def _tick(self) -> None:
        with self._lock:
            video = self._video
        if video is not None:
            frame = video.read()
            if frame is None:
                with self._lock:
                    self._close_video_locked()
                    self.status.source = "Video ended"
            else:
                with self._lock:
                    self._frame = frame
        self._send_current()

    def _send_current(self) -> None:
        with self._lock:
            link = self._link
            frame = self._frame
            width = self.status.width
            height = self.status.height
            brightness = self.status.brightness
            order = self.status.color_order
            duplicate = self.status.duplicate
        if link is None:
            raise TransportError("The Ethernet link is closed.")
        repeats = 2 if duplicate else 1
        bright = protocol.brightness_frame(brightness)
        sync = protocol.sync_frame(brightness)
        for _ in range(repeats):
            link.send(bright)
        row_bytes = width * 3
        for row in range(height):
            start = row * row_bytes
            for packet in protocol.pixel_frames(row, frame[start : start + row_bytes], order):
                link.send(packet)
        for _ in range(repeats):
            link.send(sync)
        with self._lock:
            self.status.frames_sent += 1

    def _send_brightness(self) -> None:
        with self._lock:
            link = self._link
            brightness = self.status.brightness
            duplicate = self.status.duplicate
        if link is None:
            return
        packet = protocol.brightness_frame(brightness)
        for _ in range(2 if duplicate else 1):
            link.send(packet)

    def _resize_locked(self, width: int, height: int) -> None:
        width = max(1, min(2048, int(width)))
        height = max(1, min(2048, int(height)))
        self.status.width = width
        self.status.height = height
        self._frame = protocol_blank(width, height)

    def _close_video_locked(self) -> None:
        if self._video is not None:
            self._video.close()
            self._video = None

    def _close_link(self) -> None:
        link = self._link
        self._link = None
        if link is not None:
            link.close()


def protocol_blank(width: int, height: int) -> bytes:
    return bytes(width * height * 3)


def _probe(link: FrameLink) -> list[CardState]:
    cards: list[CardState] = []
    for index in range(16):
        found = _ask(link, index, attempts=3 if index == 0 else 1)
        if found is None:
            break
        cards.append(_from_info(found))
    return cards


def _ask(link: FrameLink, index: int, attempts: int):
    for _ in range(attempts):
        link.send(protocol.discover_frame(index))
        deadline = time.monotonic() + 0.25
        while time.monotonic() < deadline:
            packet = link.recv(max(0.01, deadline - time.monotonic()))
            if not packet:
                continue
            parsed = protocol.parse_response(packet, index)
            if parsed:
                return parsed
    return None


def _from_info(info: protocol.ReceiverInfo) -> CardState:
    return CardState(
        index=info.index,
        model=info.model,
        firmware_major=info.firmware_major,
        firmware_minor=info.firmware_minor,
        width=info.width,
        height=info.height,
        uptime_ms=info.uptime_ms,
        packets=info.packets,
    )
