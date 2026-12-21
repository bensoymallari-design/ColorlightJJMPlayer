"""Local desktop server for the Colorlight control window."""

from __future__ import annotations

import json
import mimetypes
import os
import tempfile
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlparse

from PIL import Image

from .engine import PlayerEngine
from .transport import TransportError, list_interfaces

STATIC_DIR = Path(__file__).resolve().parent / "static"
ENGINE = PlayerEngine()
UPLOAD_DIR = Path(tempfile.mkdtemp(prefix="jjmplayer-"))


class Handler(BaseHTTPRequestHandler):
    server_version = "ColorlightJJMPlayer/0.1"

    def log_message(self, fmt: str, *args) -> None:
        return

    def do_GET(self) -> None:
        parsed = urlparse(self.path)
        if parsed.path == "/api/status":
            self._json(ENGINE.snapshot())
            return
        if parsed.path == "/api/interfaces":
            self._json({"interfaces": [item.__dict__ for item in list_interfaces()]})
            return
        if parsed.path == "/api/preview.png":
            self._preview()
            return
        self._static(parsed.path)

    def do_POST(self) -> None:
        parsed = urlparse(self.path)
        try:
            if parsed.path == "/api/discover":
                body = self._read_json()
                cards = ENGINE.discover(str(body.get("iface", "")), bool(body.get("simulate")))
                self._json({"cards": cards, "status": ENGINE.snapshot()})
                return
            if parsed.path == "/api/configure":
                body = self._read_json()
                ENGINE.configure(
                    width=body.get("width"),
                    height=body.get("height"),
                    brightness=body.get("brightness"),
                    color_order=body.get("color_order"),
                    fps=body.get("fps"),
                    duplicate=body.get("duplicate"),
                )
                self._json(ENGINE.snapshot())
                return
            if parsed.path == "/api/pattern":
                body = self._read_json()
                ENGINE.show_pattern(str(body.get("name", "")))
                self._json(ENGINE.snapshot())
                return
            if parsed.path == "/api/brightness":
                body = self._read_json()
                ENGINE.set_brightness(int(body.get("value", 0)))
                self._json(ENGINE.snapshot())
                return
            if parsed.path == "/api/blank":
                ENGINE.blank()
                self._json(ENGINE.snapshot())
                return
            if parsed.path == "/api/stop":
                ENGINE.stop_output()
                self._json(ENGINE.snapshot())
                return
            if parsed.path == "/api/disconnect":
                ENGINE.disconnect()
                self._json(ENGINE.snapshot())
                return
            if parsed.path == "/api/image":
                path, mode = self._save_upload()
                ENGINE.show_image(path, mode)
                self._json(ENGINE.snapshot())
                return
            if parsed.path == "/api/video":
                path, mode = self._save_upload()
                loop = self.headers.get("X-Loop", "1") != "0"
                ENGINE.show_video(path, loop=loop, mode=mode)
                self._json(ENGINE.snapshot())
                return
        except (TransportError, ValueError, RuntimeError, OSError) as exc:
            self._json({"error": str(exc)}, status=400)
            return
        self._json({"error": "Unknown action"}, status=404)

    def _preview(self) -> None:
        width, height, rgb = ENGINE.preview_rgb()
        image = Image.frombytes("RGB", (width, height), rgb)
        scale = max(1, min(8, 640 // max(width, 1)))
        if scale > 1:
            image = image.resize((width * scale, height * scale), Image.Resampling.NEAREST)
        from io import BytesIO

        buffer = BytesIO()
        image.save(buffer, format="PNG")
        payload = buffer.getvalue()
        self.send_response(200)
        self.send_header("Content-Type", "image/png")
        self.send_header("Cache-Control", "no-store")
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)

    def _static(self, path: str) -> None:
        relative = "index.html" if path in ("", "/") else path.lstrip("/")
        target = (STATIC_DIR / relative).resolve()
        if not str(target).startswith(str(STATIC_DIR)) or not target.is_file():
            self.send_error(404)
            return
        data = target.read_bytes()
        content_type = mimetypes.guess_type(target.name)[0] or "application/octet-stream"
        self.send_response(200)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def _read_json(self) -> dict:
        length = int(self.headers.get("Content-Length", "0"))
        if length <= 0:
            return {}
        raw = self.rfile.read(length)
        return json.loads(raw.decode("utf-8"))

    def _save_upload(self) -> tuple[str, str]:
        length = int(self.headers.get("Content-Length", "0"))
        if length <= 0 or length > 200 * 1024 * 1024:
            raise ValueError("Choose a file smaller than 200 MB.")
        filename = os.path.basename(self.headers.get("X-Filename", "upload.bin"))
        mode = self.headers.get("X-Fit", "contain")
        if mode not in ("contain", "cover", "stretch"):
            mode = "contain"
        target = UPLOAD_DIR / filename
        target.write_bytes(self.rfile.read(length))
        return str(target), mode

    def _json(self, payload: dict, status: int = 200) -> None:
        data = json.dumps(payload).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)


def serve(host: str, port: int) -> ThreadingHTTPServer:
    httpd = ThreadingHTTPServer((host, port), Handler)
    thread = threading.Thread(target=httpd.serve_forever, name="jjmplayer-http", daemon=True)
    thread.start()
    return httpd
