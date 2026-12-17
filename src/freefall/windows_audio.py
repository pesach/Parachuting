"""Windows dictation. Stop capture before requesting consent for each cloud upload."""
import asyncio
import json
import sys
import threading

from .audio.local_speech import install, is_local, problem
from .audio.stt import make_stt
from .audio.vad import rms_dbfs
from .config import Config, DEFAULT_BASE_URLS
from .providers._http import aclose_all


def devices():
    import sounddevice as sd

    # The other host APIs expose the same hardware again, plus driver aliases.
    host = next((h for h in sd.query_hostapis() if h["name"] == "Windows WASAPI"), None)
    if host is None:
        return []
    available = sd.query_devices()
    choices = []
    for index in host["devices"]:
        device = available[index]
        if not device["max_input_channels"]:
            continue
        endpoint = device["name"]
        if endpoint.casefold().startswith(("stereo mix", "what u hear", "wave out mix", "cable output")):
            continue
        default = index == host["default_input_device"]
        # Retain the exact endpoint for the stale-selection check in record().
        label = endpoint.split(" (", 1)[0] if default else endpoint
        choices.append({"index": index, "endpoint": endpoint, "isDefault": default,
                        "name": "Windows default · " + label if default else label})
    return sorted(choices, key=lambda item: not item["isDefault"])


CLOUD = {"openai:gpt-4o-mini-transcribe", "gemini:gemini-3.5-flash-lite", "deepseek:asr"}


def check_engine(spec, cfg):
    if is_local(spec):
        return problem(spec)
    if spec not in CLOUD:
        return "Choose a supported speech engine."
    vendor = spec.split(":")[0]
    if cfg.base_url(vendor) != DEFAULT_BASE_URLS[vendor]:
        return "Remove the custom speech endpoint to use cloud dictation."
    if not cfg.api_key(vendor):
        return "Save the speech provider key in Settings or select Windows speech."
    return None


def download(spec, watch_parent=False):
    if not is_local(spec):
        raise ValueError("Unknown speech model")
    cancelled = threading.Event()

    def watch():
        import os
        os.read(sys.stdin.fileno(), 1)
        cancelled.set()

    if watch_parent:
        threading.Thread(target=watch, daemon=True).start()
    last = -1

    def progress(fraction):
        nonlocal last
        if cancelled.is_set():
            raise InterruptedError("Download cancelled")
        percent = min(100, int(fraction * 100))
        if percent > last:
            print(json.dumps({"progress": percent}), flush=True)
            last = percent

    install(spec, progress=progress)
    return {"installed": True}


async def record(spec):
    import sounddevice as sd

    cfg = Config()
    error = check_engine(spec, cfg)
    if error:
        return {"error": error}
    selected = json.loads(sys.stdin.readline())
    available = devices()
    if selected is None:
        selected = next((d for d in available if d["isDefault"]), None)
    if selected not in available:
        return {"error": "Check your Windows input device or refresh microphones in Settings."}
    index = selected["index"]
    rate = int(sd.query_devices(index)["default_samplerate"])
    audio = bytearray()
    peak_db = -120.0
    report_at = 0
    quiet = True
    finished = threading.Event()
    warm_ready = threading.Event()
    partial_busy = threading.Lock()
    stdout_lock = threading.Lock()
    next_partial = rate * 2  # Wait ~1s of 16-bit mono audio before first partial.
    submit = []
    local = is_local(spec)

    def emit(payload):
        with stdout_lock:
            print(json.dumps(payload, separators=(",", ":")), flush=True)

    def warm_local():
        try:
            from .audio.local_speech import _run
            _run(spec, None)
            warm_ready.set()
        except Exception:
            pass

    def emit_partial(snapshot):
        try:
            from .audio.local_speech import _run
            text = _run(spec, snapshot, rate).strip()
            if text and not finished.is_set():
                emit({"partial": text})
        except Exception:
            pass
        finally:
            partial_busy.release()

    def wait_for_user():
        if sys.stdin.readline().strip() == "finish":
            submit.append(True)
        finished.set()

    if local:
        threading.Thread(target=warm_local, daemon=True).start()

    with sd.RawInputStream(device=index, samplerate=rate, channels=1, dtype="int16") as stream:
        threading.Thread(target=wait_for_user, daemon=True).start()
        emit({"ready": True})
        while not finished.is_set() and len(audio) < rate * 2 * 60:
            block, overflow = stream.read(rate // 20)
            if overflow:
                return {"error": "Audio dropped. Try recording again."}
            audio.extend(block)
            # Send only a coarse local reading every 200 ms. SAPI uses its own level scale.
            peak_db = max(peak_db, rms_dbfs(bytes(block)))
            quiet = quiet and peak_db < -60.0
            if len(audio) >= report_at:
                level = max(0, min(100, round((peak_db + 72) * 100 / 72)))
                emit({"level": level})
                report_at = len(audio) + rate * 2 // 5
                peak_db = -120.0
            if local and not quiet and warm_ready.is_set() and len(audio) >= next_partial:
                if partial_busy.acquire(blocking=False):
                    next_partial = len(audio) + rate * 2
                    threading.Thread(target=emit_partial, args=(bytes(audio),), daemon=True).start()
    if not finished.is_set():
        emit({"full": True})
        finished.wait()
    if not submit or len(audio) < rate // 2:
        return {"error": "Speak for at least a quarter second after Recording appears. No audio sent."}
    # A quiet voice can fall below the meter floor. Only reject digital silence.
    if not any(audio):
        return {"error": "No sound detected. Unmute and try again or change the microphone in Settings. No audio sent."}
    if spec in CLOUD:
        if quiet:
            emit({"quiet": True})
        emit({"confirm": True})
        if sys.stdin.readline().strip() != "transcribe":
            return {"error": "Recording discarded."}
    try:
        stt = make_stt(spec, cfg)
        return {"text": await stt.transcribe(bytes(audio), rate)}
    finally:
        await aclose_all()


def main():
    try:
        if sys.argv[1:] == ["devices"]:
            return {"devices": devices()}
        elif sys.argv[1] in {"install", "install-ui"}:
            return download(sys.argv[2], sys.argv[1] == "install-ui")
        elif sys.argv[1] == "record":
            return asyncio.run(record(sys.argv[2]))
        else:
            return {"error": "Choose a speech command."}
    except Exception:
        if sys.argv[1:2] in (["install"], ["install-ui"]):
            message = "Download or verification failed. Check your connection and free disk space, then retry."
        elif sys.argv[1:2] == ["devices"]:
            message = "Check the input device in Windows Sound settings and try again."
        elif sys.argv[-1] in CLOUD:
            message = "Check microphone access, provider key, quota and connection."
        else:
            message = "Check microphone access and reinstall the selected speech model."
        return {"error": message}


if __name__ == "__main__":
    print(json.dumps(main()))
