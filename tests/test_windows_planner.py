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


def test_safe_review_text_rejects_invisible_and_control_chars():
    assert windows._safe_review_text("Click the Save button.\nThen confirm.")
    assert not windows._safe_review_text("")
    assert not windows._safe_review_text("   \t\n ")
    assert not windows._safe_review_text("a" * 2001)
    assert not windows._safe_review_text("Click\x00Save")
    # Bidi override (U+202E), zero-width space (U+200B), and supplementary-plane tag (U+E0001)
    assert not windows._safe_review_text("Click \u202eSave")
    assert not windows._safe_review_text("Click \u200bSave")
    assert not windows._safe_review_text("Click \U000e0001Save")
    assert not windows._safe_review_text("Click\x07Save")


def test_windows_audio_cap_keeps_audio_and_waits_for_consent(monkeypatch, capsys):
    import asyncio
    import threading
    import types
    from freefall import windows_audio

    device = {"index": 0, "endpoint": "Test Mic", "isDefault": True, "name": "Windows default · Test Mic"}
    monkeypatch.setattr(windows_audio, "devices", lambda: [device])
    monkeypatch.setenv("OPENAI_API_KEY", "sk-test")

    cap_hit = threading.Event()

    class FakeStream:
        def __init__(self, **kwargs):
            self.calls = 0

        def __enter__(self):
            return self

        def __exit__(self, *args):
            cap_hit.set()
            return False

        def read(self, frames):
            self.calls += 1
            # Fill 60 seconds in 2 reads so the cap triggers immediately.
            return (b"\x01\x00" * (frames * 600), False)

    fake_sd = types.SimpleNamespace(
        query_devices=lambda idx=None: {"default_samplerate": 16000},
        RawInputStream=FakeStream,
    )
    monkeypatch.setitem(sys.modules, "sounddevice", fake_sd)

    captured = {}

    class FakeSTT:
        async def transcribe(self, pcm, rate):
            captured["len"] = len(pcm)
            captured["rate"] = rate
            return "hello from cap"

    monkeypatch.setattr(windows_audio, "make_stt", lambda spec, cfg: FakeSTT())

    call_num = {"n": 0}

    def fake_readline():
        call_num["n"] += 1
        if call_num["n"] == 1:
            return json.dumps(device) + "\n"
        cap_hit.wait(timeout=5)
        return "finish\n" if call_num["n"] == 2 else "transcribe\n"

    monkeypatch.setattr(sys, "stdin", types.SimpleNamespace(readline=fake_readline))

    reply = asyncio.run(windows_audio.record("openai:gpt-4o-mini-transcribe"))
    out = capsys.readouterr().out.splitlines()
    assert '{"ready":true}' in out
    assert '{"full":true}' in out
    assert '{"confirm":true}' in out
    assert reply == {"text": "hello from cap"}
    assert captured["rate"] == 16000
    assert captured["len"] >= 16000 * 2 * 60


def test_plan_command_ask_valid_and_invalid():
    ok = windows.plan_command('ask "Which file?" ["Report A", "Report B"]', "Drive", "pixels", 800, 600, 800, 600)
    assert ok == {"op": "ask", "text": "Which file?", "choices": ["Report A", "Report B"], "x": 0, "y": 0, "amount": 0}
    # Fewer than 2 choices rejected
    assert "error" in windows.plan_command('ask "Pick one?" ["Only one"]', "Drive", "pixels", 800, 600, 800, 600)
    # More than 5 choices rejected
    assert "error" in windows.plan_command('ask "Pick?" ["1","2","3","4","5","6"]', "Drive", "pixels", 800, 600, 800, 600)
    # Invisible Unicode bidi override rejected
    assert "error" in windows.plan_command('ask "Pick \u202eone?" ["A", "B"]', "Drive", "pixels", 800, 600, 800, 600)
    assert "error" in windows.plan_command('ask "Pick?" ["A", "B\u200b"]', "Drive", "pixels", 800, 600, 800, 600)


def test_step_local_open_source_providers_validation():
    import asyncio
    for vendor in ("lmstudio", "ollama", "vllm", "openai-compatible"):
        res = asyncio.run(windows.step({
            "spec": f"{vendor}:qwen2.5vl-cloud",
            "mode": "Preview",
            "jpeg": "",
            "request": "What is shown?",
            "controls": "",
            "history": [],
        }))
        assert res == {"error": "Select a locally installed vision model."}
        bad_ep = asyncio.run(windows.step({
            "spec": f"{vendor}:qwen2.5vl:7b",
            "endpoint": "http://example.com/v1",
            "mode": "Preview",
            "jpeg": "",
            "request": "What is shown?",
            "controls": "",
            "history": [],
        }))
        assert bad_ep == {"error": "Use a localhost http:// or remote https:// model server URL ending in /v1."}
        # Loopback http://localhost:<port>/v1 is allowed (still rejects "cloud" model name locally)
        loopback_ep = asyncio.run(windows.step({
            "spec": f"{vendor}:qwen2.5vl-cloud",
            "endpoint": "http://localhost:8080/v1",
            "mode": "Preview",
            "jpeg": "",
            "request": "What is shown?",
            "controls": "",
            "history": [],
        }))
        assert loopback_ep == {"error": "Select a locally installed vision model."}


def test_step_retries_once_on_ollama_unreadable_reply(monkeypatch):
    import asyncio
    import base64
    from io import BytesIO
    from PIL import Image
    from freefall.providers.base import ProviderError

    buf = BytesIO()
    Image.new("RGB", (64, 64), "white").save(buf, "JPEG")
    jpeg_b64 = base64.b64encode(buf.getvalue()).decode("ascii")

    calls = {"n": 0}

    class FakeOllama:
        name = "ollama:qwen2.5vl:7b"
        requires_finish = False

        async def stream(self, messages, *, images=(), tools=(), max_tokens=256):
            calls["n"] += 1
            if calls["n"] == 1:
                raise ProviderError("HTTP 500 from localhost: XML syntax error on line 3: unexpected EOF")
            yield 'done "Ready"'

    monkeypatch.setattr(windows, "get_provider", lambda spec, cfg: FakeOllama())
    res = asyncio.run(windows.step({
        "spec": "ollama:qwen2.5vl:7b",
        "mode": "Preview",
        "jpeg": jpeg_b64,
        "request": "Check window",
        "controls": "",
        "history": [],
    }))
    assert calls["n"] == 2
    assert res["op"] == "done"
    assert res["text"] == "Ready"


def test_python_csharp_plan_contract():
    from pathlib import Path
    import re
    program_cs = (Path(__file__).resolve().parents[1] / "windows" / "Program.cs").read_text(encoding="utf-8")
    m = re.search(r"public class Plan\s*\{(.*?)\n    \}", program_cs, re.S)
    assert m, "Could not locate class Plan in windows/Program.cs"
    cs_fields = set(re.findall(r"public\s+\S+\s+(\w+)\s*\{\s*get\s*;\s*set\s*;\s*\}", m.group(1)))
    assert {"op", "x", "y", "endX", "endY", "amount", "text", "choices", "error"}.issubset(cs_fields)

    samples = [
        windows.plan_command("click 100 200", "Drive", "pixels", 800, 600, 800, 600),
        windows.plan_command("drag 10 20 100 120", "Drive", "pixels", 800, 600, 800, 600),
        windows.plan_command("scroll 10 20 0 -3", "Drive", "pixels", 800, 600, 800, 600),
        windows.plan_command('ask "Which?" ["A", "B"]', "Drive", "pixels", 800, 600, 800, 600),
        windows.plan_command('done "All set"', "Preview", "pixels", 800, 600, 800, 600),
        windows.plan_command("invalid", "Preview", "pixels", 800, 600, 800, 600),
    ]
    for sample in samples:
        assert set(sample.keys()).issubset(cs_fields), f"Unknown Plan field(s): {set(sample.keys()) - cs_fields}"


def test_step_emits_typed_status_events(monkeypatch):
    import asyncio
    import base64
    from io import BytesIO
    from PIL import Image

    buf = BytesIO()
    Image.new("RGB", (64, 64), "white").save(buf, "JPEG")
    jpeg_b64 = base64.b64encode(buf.getvalue()).decode("ascii")

    class FakeProvider:
        name = "openai:gpt-4.1-mini"
        requires_finish = False

        async def stream(self, messages, *, images=(), tools=(), max_tokens=256):
            yield 'done "OK"'

    monkeypatch.setattr(windows, "get_provider", lambda spec, cfg: FakeProvider())
    monkeypatch.setenv("OPENAI_API_KEY", "sk-test")
    events = []
    res = asyncio.run(windows.step({
        "spec": "openai:gpt-4.1-mini",
        "mode": "Preview",
        "jpeg": jpeg_b64,
        "request": "Check",
        "controls": "",
        "history": [],
    }, emit=events.append))
    assert events == ["Preparing frame", "Connecting to model", "Receiving response"]
    assert res["op"] == "done"
