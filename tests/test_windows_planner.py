"""Exercise the actual desktop parser and worker without dispatching input."""
import asyncio
import json
import subprocess
import sys

import pytest

from freefall import windows


def parse(command, mode="Drive", space="pixels"):
    return windows.plan_command(command, mode, space, 776, 683, 776, 683)


@pytest.mark.parametrize("key,expected", [
    ("backspace", "backspace"), ("del", "delete"), ("delete", "delete"),
    ("ctrl+a", "ctrl+a"), ("shift+tab", "shift+tab"),
])
def test_windows_key(key, expected):
    assert parse("press " + key)["text"] == expected
    assert "error" in parse("press " + key, "Background")


@pytest.mark.parametrize("line,op", [
    ("double 667 51", "double"), ("click 667 51 right", "right"),
    ("move 667 51", "move"), ("drag 667 51 0 0", "drag"),
])
def test_drive_pointer(line, op):
    result = parse(line)
    assert (result["op"], result["x"], result["y"]) == (op, 667, 51)
    assert "error" in parse(line, "Background")


def test_grid_edges_and_typing():
    assert parse("click 1000 1000", space="norm1000")["x"] == 775
    assert parse("scroll 667 51 -1 0", "Background")["amount"] == -1
    assert "error" in parse("scroll 667 51 1 1")
    assert "error" in parse("scroll 667 51 0 21")
    assert "error" in parse("drag 667 51 667 51")
    assert parse("expand 667 51", "Background")["op"] == "expand"
    assert parse("collapse 667 51", "Background")["op"] == "collapse"
    assert "error" in parse('type "Parachuting"', "Background")
    assert parse('type 667 51 "Parachuting"', "Background")["x"] == 667
    assert parse('type "Parachuting"')["text"] == "Parachuting"
    assert "error" in parse("press alt+f4")
    assert "error" in parse("press enter\npress enter")


def test_invalid_spec_and_worker_frames():
    for spec in ("", "codex:", "codex:.."):
        assert "error" in asyncio.run(windows.step({"spec": spec}))
    request = json.dumps({"spec": ""}) + "\n"
    result = subprocess.run(
        [sys.executable, "-m", "freefall.windows", "worker"],
        input=request * 2, text=True, capture_output=True, check=True, timeout=20,
    )
    assert len(result.stdout.splitlines()) == 2
    assert all("error" in json.loads(line) for line in result.stdout.splitlines())
