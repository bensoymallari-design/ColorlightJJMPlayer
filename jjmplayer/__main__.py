"""Start the ColorlightJJMPlayer desktop window."""

from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
import time
import webbrowser

from .server import serve


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Control a Colorlight receiving card from this computer.")
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--no-browser", action="store_true")
    args = parser.parse_args(argv)

    httpd = serve(args.host, args.port)
    url = f"http://{args.host}:{args.port}/"
    print(f"ColorlightJJMPlayer is running at {url}", flush=True)
    print("Connect the receiving card to a gigabit Ethernet port, then press Discover.", flush=True)
    if not args.no_browser:
        _open_window(url)
    try:
        while True:
            time.sleep(0.5)
    except KeyboardInterrupt:
        print("\nStopping.", flush=True)
    finally:
        httpd.shutdown()
    return 0


def _open_window(url: str) -> None:
    chrome = _chrome()
    if chrome:
        subprocess.Popen(
            [chrome, f"--app={url}", "--new-window"],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
        )
        return
    webbrowser.open(url)


def _chrome() -> str | None:
    for name in ("google-chrome", "google-chrome-stable", "chromium", "chromium-browser", "msedge"):
        path = shutil.which(name)
        if path:
            return path
    return None


if __name__ == "__main__":
    sys.exit(main())
