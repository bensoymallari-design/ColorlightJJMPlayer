"""Raw Ethernet transports for Linux, macOS, and Windows."""

from __future__ import annotations

import os
import platform
import socket
import struct
import time
from dataclasses import dataclass


class TransportError(RuntimeError):
    pass


@dataclass(frozen=True)
class InterfaceInfo:
    name: str
    label: str
    mac: str
    up: bool
    speed_mbps: int | None
    wired: bool


class FrameLink:
    def send(self, frame: bytes) -> None:
        raise NotImplementedError

    def recv(self, timeout: float) -> bytes | None:
        raise NotImplementedError

    def close(self) -> None:
        raise NotImplementedError


def list_interfaces() -> list[InterfaceInfo]:
    system = platform.system()
    if system == "Linux":
        return _linux_interfaces()
    if system == "Darwin":
        return _generic_interfaces()
    if system == "Windows":
        return _windows_interfaces()
    return _generic_interfaces()


def open_link(iface: str) -> FrameLink:
    system = platform.system()
    if system == "Linux":
        return LinuxLink(iface)
    if system == "Darwin":
        return MacLink(iface)
    if system == "Windows":
        return WindowsLink(iface)
    raise TransportError(f"Raw Ethernet is not supported on {system}.")


def privilege_hint() -> str:
    system = platform.system()
    if system == "Linux":
        return (
            "Linux needs permission to send raw Ethernet frames. Run the app with sudo, "
            "or grant the capability once with: sudo setcap cap_net_raw,cap_net_admin+ep $(readlink -f $(which python3))"
        )
    if system == "Darwin":
        return (
            "macOS needs access to /dev/bpf. Run the app with sudo, or allow BPF devices with: "
            "sudo chmod o+rw /dev/bpf*"
        )
    if system == "Windows":
        return (
            "Windows needs Npcap installed from https://npcap.com with WinPcap compatibility enabled, "
            "and the app should be started as Administrator."
        )
    return "This operating system cannot open a raw Ethernet socket."


class LinuxLink(FrameLink):
    def __init__(self, iface: str) -> None:
        try:
            self._sock = socket.socket(socket.AF_PACKET, socket.SOCK_RAW, socket.htons(0x0003))
            self._sock.bind((iface, 0))
            self._sock.settimeout(0.2)
        except PermissionError as exc:
            raise TransportError(privilege_hint()) from exc
        except OSError as exc:
            raise TransportError(f"Could not open {iface}: {exc}") from exc

    def send(self, frame: bytes) -> None:
        self._sock.send(frame)

    def recv(self, timeout: float) -> bytes | None:
        self._sock.settimeout(timeout)
        try:
            data, _addr = self._sock.recvfrom(2048)
        except socket.timeout:
            return None
        return data

    def close(self) -> None:
        self._sock.close()


class MacLink(FrameLink):
    # Darwin ioctl encodings for BPF.
    BIOCSETIF = 0x8020426C
    BIOCSHDRCMPLT = 0x80044275
    BIOCIMMEDIATE = 0x80044270
    BIOCSBLEN = 0xC0044266

    def __init__(self, iface: str) -> None:
        import fcntl

        self._fcntl = fcntl
        fd = -1
        last_error = "no BPF device was free"
        for index in range(256):
            path = f"/dev/bpf{index}"
            try:
                fd = os.open(path, os.O_RDWR)
                break
            except OSError as exc:
                last_error = str(exc)
        if fd < 0:
            raise TransportError(f"{privilege_hint()} ({last_error})")
        self._fd = fd
        try:
            buf_len = struct.pack("I", 4096)
            fcntl.ioctl(fd, self.BIOCSBLEN, buf_len)
            ifreq = iface.encode("ascii")[:15].ljust(16, b"\0") + b"\0" * 16
            fcntl.ioctl(fd, self.BIOCSETIF, ifreq)
            fcntl.ioctl(fd, self.BIOCSHDRCMPLT, struct.pack("I", 1))
            fcntl.ioctl(fd, self.BIOCIMMEDIATE, struct.pack("I", 1))
        except OSError as exc:
            os.close(fd)
            raise TransportError(f"Could not bind BPF to {iface}: {exc}") from exc

    def send(self, frame: bytes) -> None:
        os.write(self._fd, frame)

    def recv(self, timeout: float) -> bytes | None:
        import select

        ready, _, _ = select.select([self._fd], [], [], timeout)
        if not ready:
            return None
        blob = os.read(self._fd, 4096)
        return _first_bpf_frame(blob)

    def close(self) -> None:
        os.close(self._fd)


class WindowsLink(FrameLink):
    def __init__(self, iface: str) -> None:
        self._pcap = _load_npcap()
        errbuf = ctypes_buffer()
        handle = self._pcap.pcap_open_live(iface.encode("utf-8"), 2048, 1, 50, errbuf)
        if not handle:
            detail = errbuf.value.decode("utf-8", "replace")
            raise TransportError(f"Could not open {iface}: {detail}. {privilege_hint()}")
        self._handle = handle

    def send(self, frame: bytes) -> None:
        import ctypes

        buf = (ctypes.c_ubyte * len(frame)).from_buffer_copy(frame)
        if self._pcap.pcap_sendpacket(self._handle, buf, len(frame)) != 0:
            raise TransportError("Npcp failed to send a frame.")

    def recv(self, timeout: float) -> bytes | None:
        deadline = time.monotonic() + timeout
        header = ctypes_void_p()
        data = ctypes_void_p()
        while time.monotonic() < deadline:
            result = self._pcap.pcap_next_ex(self._handle, ctypes_byref(header), ctypes_byref(data))
            if result == 1 and header and data:
                capture = ctypes_cast_header(header)
                length = capture.caplen
                raw = ctypes_string_at(data, length)
                return raw
            if result < 0:
                return None
            time.sleep(0.005)
        return None

    def close(self) -> None:
        self._pcap.pcap_close(self._handle)


def _linux_interfaces() -> list[InterfaceInfo]:
    found: list[InterfaceInfo] = []
    base = "/sys/class/net"
    for name in sorted(os.listdir(base)):
        if name == "lo":
            continue
        path = os.path.join(base, name)
        mac = _read_text(os.path.join(path, "address")) or ""
        state = _read_text(os.path.join(path, "operstate")) or "unknown"
        speed_text = _read_text(os.path.join(path, "speed"))
        speed = int(speed_text) if speed_text and speed_text.lstrip("-").isdigit() and int(speed_text) > 0 else None
        wireless = os.path.exists(os.path.join(path, "wireless")) or name.startswith(("wl", "ww"))
        kind = "Wi-Fi" if wireless else "Ethernet"
        speed_label = f" · {speed} Mb/s" if speed else ""
        found.append(
            InterfaceInfo(
                name=name,
                label=f"{name} · {kind} · {state}{speed_label}",
                mac=mac,
                up=state == "up",
                speed_mbps=speed,
                wired=not wireless,
            )
        )
    physical = [item for item in found if not item.name.startswith(("docker", "veth", "br-", "virbr", "tun", "tap"))]
    chosen = physical or found
    chosen.sort(key=lambda item: (not item.wired, not item.up, item.name))
    return chosen


def _generic_interfaces() -> list[InterfaceInfo]:
    found = []
    for _index, name in socket.if_nameindex():
        if name == "lo0" or name == "lo":
            continue
        found.append(
            InterfaceInfo(
                name=name,
                label=name,
                mac="",
                up=True,
                speed_mbps=None,
                wired=not name.startswith(("wl", "awdl", "llw", "utun")),
            )
        )
    return found


def _windows_interfaces() -> list[InterfaceInfo]:
    try:
        pcap = _load_npcap()
    except TransportError:
        return _generic_interfaces()
    return _npcap_interfaces(pcap)


def _read_text(path: str) -> str | None:
    try:
        with open(path, encoding="utf-8") as handle:
            return handle.read().strip()
    except OSError:
        return None


def _first_bpf_frame(blob: bytes) -> bytes | None:
    # struct bpf_hdr is bh_tstamp (8) + caplen + datalen + hdrlen, aligned.
    if len(blob) < 18:
        return None
    caplen = struct.unpack_from("I", blob, 8)[0]
    hdrlen = struct.unpack_from("H", blob, 16)[0]
    start = hdrlen
    end = start + caplen
    if end > len(blob):
        return None
    return blob[start:end]


def _load_npcap():
    import ctypes

    try:
        pcap = ctypes.WinDLL("wpcap.dll")
    except OSError as exc:
        raise TransportError(privilege_hint()) from exc
    pcap.pcap_open_live.restype = ctypes.c_void_p
    pcap.pcap_sendpacket.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_int]
    pcap.pcap_next_ex.restype = ctypes.c_int
    pcap.pcap_close.argtypes = [ctypes.c_void_p]
    pcap.pcap_findalldevs.restype = ctypes.c_int
    pcap.pcap_freealldevs.argtypes = [ctypes.c_void_p]
    return pcap


def _npcap_interfaces(pcap) -> list[InterfaceInfo]:
    import ctypes

    class PcapIf(ctypes.Structure):
        pass

    PcapIf._fields_ = [
        ("next", ctypes.POINTER(PcapIf)),
        ("name", ctypes.c_char_p),
        ("description", ctypes.c_char_p),
        ("addresses", ctypes.c_void_p),
        ("flags", ctypes.c_uint),
    ]
    head = ctypes.POINTER(PcapIf)()
    errbuf = ctypes.create_string_buffer(256)
    if pcap.pcap_findalldevs(ctypes.byref(head), errbuf) != 0:
        return _generic_interfaces()
    found: list[InterfaceInfo] = []
    node = head
    try:
        while node:
            item = node.contents
            name = item.name.decode("utf-8", "replace") if item.name else ""
            description = item.description.decode("utf-8", "replace") if item.description else name
            found.append(
                InterfaceInfo(
                    name=name,
                    label=description or name,
                    mac="",
                    up=True,
                    speed_mbps=None,
                    wired=True,
                )
            )
            node = item.next
    finally:
        if head:
            pcap.pcap_freealldevs(head)
    return found


# ctypes helpers kept lazy so Linux imports stay simple.
def ctypes_buffer():
    import ctypes

    return ctypes.create_string_buffer(256)


def ctypes_ubyte():
    import ctypes

    return ctypes.c_ubyte


def ctypes_void_p():
    import ctypes

    return ctypes.c_void_p()


def ctypes_byref(value):
    import ctypes

    return ctypes.byref(value)


def ctypes_cast_header(header):
    import ctypes

    class TimeVal(ctypes.Structure):
        _fields_ = [("tv_sec", ctypes.c_long), ("tv_usec", ctypes.c_long)]

    class PcapPkthdr(ctypes.Structure):
        _fields_ = [("ts", TimeVal), ("caplen", ctypes.c_uint), ("len", ctypes.c_uint)]

    return ctypes.cast(header, ctypes.POINTER(PcapPkthdr)).contents


def ctypes_string_at(data, length: int) -> bytes:
    import ctypes

    return ctypes.string_at(data, length)

