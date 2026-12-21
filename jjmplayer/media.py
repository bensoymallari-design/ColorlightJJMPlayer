"""Load still images and decode video frames to the panel size."""

from __future__ import annotations

import shutil
import subprocess
from pathlib import Path

from PIL import Image


def fit_image(path: str | Path, width: int, height: int, mode: str = "contain") -> bytes:
    image = Image.open(path).convert("RGB")
    return fit_pil(image, width, height, mode)


def fit_pil(image: Image.Image, width: int, height: int, mode: str = "contain") -> bytes:
    image = image.convert("RGB")
    if mode == "stretch":
        fitted = image.resize((width, height), Image.Resampling.LANCZOS)
        return fitted.tobytes()

    src_w, src_h = image.size
    if src_w == 0 or src_h == 0:
        return bytes(width * height * 3)
    scale = min(width / src_w, height / src_h) if mode == "contain" else max(width / src_w, height / src_h)
    new_w = max(1, round(src_w * scale))
    new_h = max(1, round(src_h * scale))
    resized = image.resize((new_w, new_h), Image.Resampling.LANCZOS)
    canvas = Image.new("RGB", (width, height), (0, 0, 0))
    canvas.paste(resized, ((width - new_w) // 2, (height - new_h) // 2))
    if mode == "cover":
        left = max(0, (new_w - width) // 2)
        top = max(0, (new_h - height) // 2)
        canvas = resized.crop((left, top, left + width, top + height))
        if canvas.size != (width, height):
            canvas = canvas.resize((width, height), Image.Resampling.LANCZOS)
    return canvas.tobytes()


def ffmpeg_available() -> bool:
    return shutil.which("ffmpeg") is not None


class VideoDecoder:
    def __init__(self, path: str, width: int, height: int, fps: int, loop: bool, mode: str) -> None:
        if not ffmpeg_available():
            raise RuntimeError("Video playback needs ffmpeg on the PATH.")
        self.width = width
        self.height = height
        self.frame_bytes = width * height * 3
        scale = _scale_filter(width, height, mode)
        command = [
            "ffmpeg",
            "-hide_banner",
            "-loglevel",
            "error",
        ]
        if loop:
            command += ["-stream_loop", "-1"]
        command += [
            "-i",
            path,
            "-an",
            "-vf",
            f"{scale},fps={fps}",
            "-f",
            "rawvideo",
            "-pix_fmt",
            "rgb24",
            "-",
        ]
        self._proc = subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.PIPE)

    def read(self) -> bytes | None:
        if not self._proc.stdout:
            return None
        data = self._proc.stdout.read(self.frame_bytes)
        if len(data) != self.frame_bytes:
            return None
        return data

    def close(self) -> None:
        if self._proc.poll() is None:
            self._proc.kill()
        self._proc.wait(timeout=2)


def _scale_filter(width: int, height: int, mode: str) -> str:
    if mode == "stretch":
        return f"scale={width}:{height}"
    if mode == "cover":
        return (
            f"scale={width}:{height}:force_original_aspect_ratio=increase,"
            f"crop={width}:{height}"
        )
    return (
        f"scale={width}:{height}:force_original_aspect_ratio=decrease,"
        f"pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:black"
    )
