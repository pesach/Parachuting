"""Optional, explicitly confirmed OpenAI dictation. Audio stays in memory."""
import asyncio
import json
import sys
import threading

from .audio.stt import make_stt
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


async def record():
    import sounddevice as sd

    cfg = Config()
    if cfg.base_url("openai") != DEFAULT_BASE_URLS["openai"]:
        return {"error": "Remove the custom OpenAI endpoint to use dictation."}
    if not cfg.api_key("openai"):
        return {"error": "Connect OpenAI in settings or use the main microphone for Windows dictation."}
    selected = json.loads(sys.stdin.readline())
    if selected not in devices():
        return {"error": "Your microphone changed. Open OpenAI dictation again to refresh the list."}
    index = selected["index"]
    rate = int(sd.query_devices(index)["default_samplerate"])
    audio = bytearray()
    finished = threading.Event()
    submit = []

    def wait_for_user():
        if sys.stdin.readline().strip() == "transcribe":
            submit.append(True)
        finished.set()

    with sd.RawInputStream(device=index, samplerate=rate, channels=1, dtype="int16") as stream:
        threading.Thread(target=wait_for_user, daemon=True).start()
        print('{"ready":true}', flush=True)
        while not finished.is_set() and len(audio) < rate * 2 * 60:
            block, overflow = stream.read(rate // 20)
            if overflow:
                return {"error": "Audio dropped. Try recording again."}
            audio.extend(block)
    if not finished.is_set():
        print('{"full":true}', flush=True)
        finished.wait()
    if not submit or len(audio) < rate // 2:
        return {"error": "Hold a recording between 0.25 and 60 seconds. No audio sent."}
    try:
        stt = make_stt("openai:gpt-4o-mini-transcribe", cfg)
        return {"text": await stt.transcribe(bytes(audio), rate)}
    finally:
        await aclose_all()


if __name__ == "__main__":
    try:
        if sys.argv[1:] == ["devices"]:
            print(json.dumps({"devices": devices()}))
        elif sys.argv[1:] == ["record"]:
            print(json.dumps(asyncio.run(record())))
    except Exception:
        if sys.argv[1:] == ["devices"]:
            print(json.dumps({"error": "Check the input device in Windows Sound settings and try again."}))
        else:
            print(json.dumps({"error": "Check your microphone access, OpenAI key and connection."}))
