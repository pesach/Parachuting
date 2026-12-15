"""Windows CLI adapter. The native panel owns capture, consent and input."""
from __future__ import annotations

import ctypes
import os
import subprocess
import sys
from pathlib import Path


def desktop_app() -> Path | None:
    """Use only the desktop binary paired with this embedded interpreter."""
    runtime = Path(sys.executable).resolve().parent
    app = runtime.parent / "Parachuting.exe"
    return app if runtime.name.lower() == "runtime" and app.is_file() else None


def _mic_status() -> str:
    import winreg

    key = r"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone"
    for hive, suffix in ((winreg.HKEY_LOCAL_MACHINE, ""), (winreg.HKEY_CURRENT_USER, ""),
                         (winreg.HKEY_CURRENT_USER, r"\NonPackaged")):
        try:
            with winreg.OpenKey(hive, key + suffix) as settings:
                if winreg.QueryValueEx(settings, "Value")[0] == "Deny":
                    return "DENIED"
        except OSError:
            continue
    # Device enumeration doesn't open an endpoint or establish permission.
    return "device found" if ctypes.windll.winmm.waveInGetNumDevs() else "no device"


def permission_checks() -> list[tuple[str, str, str]]:
    """Check local capabilities without requesting grants or reading window contents."""
    from .capture.displays import physical_pixels

    try:
        with physical_pixels():
            dpi = "per-monitor V2"
    except (AttributeError, OSError):
        dpi = "unavailable"
    try:
        import pythoncom

        # CUIAutomation activation checks the runtime, not access to every target.
        pythoncom.CoCreateInstance("{FF48DBA4-60EF-4201-AA87-54103EEF594E}", None,
                                   pythoncom.CLSCTX_INPROC_SERVER, pythoncom.IID_IUnknown)
        uia = "ok"
    except Exception:
        # pywintypes.com_error does not inherit OSError. An import failure can
        # also leave pythoncom unbound, so the exception class may be absent.
        uia = "unavailable"
    try:
        mic = _mic_status()
    except (OSError, AttributeError):
        mic = "unknown"
    return [
        ("DPI awareness", dpi, "physical desktop coordinates"),
        ("UI Automation", uia, "check control support in the selected window"),
        ("Microphone", mic, "check desktop app access in Settings > Privacy > Microphone"),
        ("UIPI", "notice", "Windows may block input to elevated windows"),
    ]


def doctor() -> int:
    from .capture.displays import cursor_position, list_displays

    print("Parachuting for Windows")
    checks = permission_checks()
    for name, status, detail in checks:
        print(f"  {name:<17} {status:<14} {detail}")
    try:
        displays = list_displays()
        for d in displays:
            print(f"  Display {d.display_id}{' main' if d.is_main else ''}: "
                  f"{d.width_pt:.0f}x{d.height_pt:.0f} px at ({d.x:.0f},{d.y:.0f})")
        x, y = cursor_position()
        print(f"  Cursor at ({x:.0f},{y:.0f})")
    except Exception:
        print("  Could not read displays. Check the active Windows desktop and pywin32.")
        return 1
    print("  Codex CLI: run codex login status in your terminal to verify sign-in.")
    if desktop_app() is None:
        print(r"  Desktop review unavailable. Run runtime\python.exe -I -B -m freefall.cli from the extracted package.")
    return int(not displays or any(status == "unavailable" for _, status, _ in checks))


def review(args) -> int:
    """Open a single local review. No CLI flag can grant input or choose a target."""
    if not args.text or not args.text.strip() or len(args.text) > 2000:
        print("Windows review needs --text with 1 to 2000 characters.")
        return 2
    if args.provider or args.no_tap or args.yes_live:
        print("Windows review accepts --text and --dry-run or --live. Choose settings in the panel.")
        return 2
    exe = desktop_app()
    if exe is None:
        print(r"Missing Parachuting.exe. Use runtime\python.exe -I -B -m freefall.cli from the extracted package.")
        return 2
    env = os.environ.copy()
    if not env.get("WINDIR") and env.get("SYSTEMROOT"):
        env["WINDIR"] = env["SYSTEMROOT"]
    flag = "--review" if args.live else "--review-preview"
    try:
        result = subprocess.run([str(exe), flag], input=args.text.encode("utf-8"),
                                stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, env=env)
    except OSError:
        print("Cannot launch Parachuting.exe. Check the extracted package.")
        return 1
    receipt = result.stdout.decode("utf-8", errors="replace").strip()
    if result.returncode or not receipt:
        print("Review closed without a result.")
        return 1
    print(receipt)
    return 0 if receipt.startswith(("Preview only.", "Model responded", "Dispatched one approved click.")) else 1
