"""Display enumeration and cursor position in native desktop coordinates."""
from __future__ import annotations

import sys
from contextlib import contextmanager

from ..types import DisplayGeometry


@contextmanager
def physical_pixels():
    """Avoid DPI virtualization without changing the calling process's DPI mode."""
    import ctypes

    user32 = ctypes.WinDLL("user32", use_last_error=True)
    switch = user32.SetThreadDpiAwarenessContext
    switch.argtypes = [ctypes.c_void_p]
    switch.restype = ctypes.c_void_p
    previous = switch(-4)  # DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
    if not previous:
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        yield
    finally:
        if not switch(previous):
            raise ctypes.WinError(ctypes.get_last_error())


def _windows_displays() -> list[DisplayGeometry]:
    import win32api

    result = []
    with physical_pixels():
        for monitor, _, _ in win32api.EnumDisplayMonitors():
            info = win32api.GetMonitorInfo(monitor)
            left, top, right, bottom = info["Monitor"]
            # MSS and the cursor use physical pixels. Applying UI scaling again
            # would shift points on high-DPI and mixed-monitor desktops.
            result.append(DisplayGeometry(int(monitor), left, top, right - left, bottom - top,
                                          scale=1.0, is_main=bool(info["Flags"] & 1)))
    return sorted(result, key=lambda d: (not d.is_main, d.x, d.y))


def _quartz():
    import Quartz  # noqa: N813

    return Quartz


def list_displays() -> list[DisplayGeometry]:
    if sys.platform == "win32":
        return _windows_displays()
    Q = _quartz()
    err, ids, count = Q.CGGetActiveDisplayList(16, None, None)
    if err:
        return []
    main = Q.CGMainDisplayID()
    out = []
    for did in list(ids)[:count]:
        b = Q.CGDisplayBounds(did)
        mode = Q.CGDisplayCopyDisplayMode(did)
        scale = 1.0
        if mode is not None and Q.CGDisplayModeGetWidth(mode):
            scale = Q.CGDisplayModeGetPixelWidth(mode) / Q.CGDisplayModeGetWidth(mode)
        out.append(
            DisplayGeometry(
                display_id=int(did),
                x=float(b.origin.x),
                y=float(b.origin.y),
                width_pt=float(b.size.width),
                height_pt=float(b.size.height),
                scale=float(scale),
                is_main=int(did) == int(main),
            )
        )
    out.sort(key=lambda d: (not d.is_main, d.x, d.y))
    return out


def cursor_position() -> tuple[float, float]:
    if sys.platform == "win32":
        import win32api

        with physical_pixels():
            return win32api.GetCursorPos()
    Q = _quartz()
    p = Q.CGEventGetLocation(Q.CGEventCreate(None))
    return float(p.x), float(p.y)


def display_at(x: float, y: float, displays: list[DisplayGeometry] | None = None) -> DisplayGeometry | None:
    for d in displays or list_displays():
        if d.x <= x < d.x + d.width_pt and d.y <= y < d.y + d.height_pt:
            return d
    return None


def pick_display(index: int = 0) -> DisplayGeometry:
    """index 0 = display under the cursor; 1..N = sorted list (main first)."""
    displays = list_displays()
    if not displays:
        raise RuntimeError("no active display: the screen is asleep or locked, wake it and retry")
    if index > 0:
        return displays[min(index, len(displays)) - 1]
    x, y = cursor_position()
    return display_at(x, y, displays) or displays[0]
