"""Read-only Windows checks using the current session, no grants or desktop input."""
import ctypes
import sys

import pytest

pytestmark = pytest.mark.skipif(sys.platform != "win32", reason="Windows-only")


def test_display_coordinates_are_native_and_restore_thread_dpi():
    import win32api

    from freefall.capture.displays import cursor_position, display_at, list_displays

    context = ctypes.windll.user32.GetThreadDpiAwarenessContext
    context.restype = ctypes.c_void_p
    initial = context()
    displays = list_displays()
    assert displays[0].is_main
    assert len(displays) == len(win32api.EnumDisplayMonitors())
    primary = win32api.EnumDisplaySettings(None, -1)
    assert (displays[0].width_pt, displays[0].height_pt) == (primary.PelsWidth, primary.PelsHeight)
    assert display_at(*cursor_position(), displays) is not None
    assert context() == initial


def test_doctor_checks_windows_capabilities():
    from freefall.cli import _perm_checks

    names = {name for name, _, _ in _perm_checks()}
    assert {"UI Automation", "Microphone", "DPI awareness", "UIPI"} <= names
    assert not names.intersection({"Quartz", "Input Monitoring", "Post events"})


def test_windows_prompts_use_control():
    from freefall.brain.prompt import system_prompt
    from freefall.live.agent import LIVE_PROMPT

    for prompt in (system_prompt(), LIVE_PROMPT):
        assert "Windows" in prompt
        assert "ctrl+" in prompt
        assert "cmd+" not in prompt


def test_run_help_explains_review(capsys):
    from freefall.cli import build_parser

    parser = build_parser()
    assert "Windows" in parser.description
    with pytest.raises(SystemExit):
        parser.parse_args(["run", "--help"])
    assert "review" in capsys.readouterr().out.lower()
