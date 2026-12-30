"""Watchdog that keeps the CLR Launcher work session moving.

Usage:
  python tools/work_watchdog.py --beat "what I just did"   # update heartbeat
  python tools/work_watchdog.py --watch                    # run in background; nag if stale
  python tools/work_watchdog.py --status                   # print idle seconds

The watcher shows a Windows balloon + nagging dialog whenever the heartbeat
is stale for more than STALE_SEC seconds, so the session never silently stalls.
"""
import argparse
import ctypes
import os
import sys
import time
from ctypes import wintypes

HERE = os.path.dirname(os.path.abspath(__file__))
HEARTBEAT = os.path.join(HERE, "heartbeat.txt")
STALE_SEC = 240
NAG_SEC = 120

user32 = ctypes.windll.user32


class NOTIFYICONDATA(ctypes.Structure):
    _fields_ = [
        ("cbSize", wintypes.DWORD),
        ("hWnd", wintypes.HWND),
        ("uID", wintypes.UINT),
        ("uFlags", wintypes.UINT),
        ("uCallbackMessage", wintypes.UINT),
        ("hIcon", wintypes.HICON),
        ("szTip", wintypes.WCHAR * 128),
        ("dwState", wintypes.DWORD),
        ("dwStateMask", wintypes.DWORD),
        ("szInfo", wintypes.WCHAR * 256),
        ("uTimeout", wintypes.UINT),
        ("szInfoTitle", wintypes.WCHAR * 64),
        ("dwInfoFlags", wintypes.DWORD),
    ]


def beat(label: str):
    with open(HEARTBEAT, "w", encoding="utf-8") as f:
        f.write(f"{time.time():.3f}\n{label}\n")
    print("BEAT:", label)


def read_beat():
    if not os.path.exists(HEARTBEAT):
        return 0.0, "start"
    lines = open(HEARTBEAT, encoding="utf-8", errors="replace").read().splitlines()
    try:
        return float(lines[0]), (lines[1] if len(lines) > 1 else "")
    except ValueError:
        return 0.0, ""


def nag(msg: str):
    # Tray balloon (non-blocking)
    try:
        nid = NOTIFYICONDATA()
        nid.cbSize = ctypes.sizeof(NOTIFYICONDATA)
        nid.uFlags = 0x00000001 | 0x00000010  # NIF_MESSAGE | NIF_INFO
        nid.uCallbackMessage = 0x8000
        nid.szInfoTitle = "CLR Launcher ·Work Watchdog"
        nid.szInfo = msg[:240]
        nid.uTimeout = 8000
        nid.dwInfoFlags = 0x00000002  # NIIF_WARNING
        user32.Shell_NotifyIconW(0, ctypes.byref(nid))
        user32.Shell_NotifyIconW(2, ctypes.byref(nid))
    except Exception:
        pass
    # Log the reminder without stealing focus from the game
    with open(os.path.join(HERE, "watchdog.log"), "a", encoding="utf-8") as f:
        f.write(f"{time.strftime('%Y-%m-%d %H:%M:%S')} NAG {msg}\n")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--beat", help="record progress label")
    ap.add_argument("--watch", action="store_true", help="watch heartbeat and nag")
    ap.add_argument("--status", action="store_true")
    args = ap.parse_args()

    if args.beat:
        beat(args.beat)
        return
    ts, label = read_beat()
    idle = max(0.0, time.time() - ts)
    if args.status:
        print(f"idle={idle:.1f}s last='{label}'")
        return
    if args.watch:
        beat("watchdog started")
        last_nag = 0.0
        while True:
            ts, label = read_beat()
            idle = max(0.0, time.time() - ts)
            if idle >= STALE_SEC and time.time() - last_nag >= NAG_SEC:
                nag(f"Простой {int(idle)} сек после: {label}\nПродолжай работу над CLR Launcher!")
                last_nag = time.time()
                beat("watchdog nag shown")
            time.sleep(5)


if __name__ == "__main__":
    main()
