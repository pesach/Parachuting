"""On-device transcription adapted from walidboulanouar/freefall e369e3e.
Copyright (c) 2026 Freefall contributors, MIT license, see LICENSE.

Only install() requests model files. Transcription accepts mono PCM16 and
uses local ONNX files pinned by revision, byte count and SHA-256.
"""

from __future__ import annotations

import asyncio
import hashlib
import importlib.util
import locale
import os
import sys
import tempfile
import threading
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Callable

import httpx

RATE = 16_000
THREADS = 4
CHUNK = 1 << 20


class LocalSpeechError(RuntimeError):
    """The local model cannot run. The message is for the user."""


@dataclass(frozen=True)
class LocalModel:
    folder: str
    repo: str
    revision: str
    files: dict[str, tuple[str, int, str]]  # saved name: (name in the repo, bytes, sha256)
    kind: str  # onnx-asr's model type
    variant: str  # the file name suffix onnx-asr looks for
    languages: tuple[str, ...] = ()  # must be told the language, one of these; () detects it


MODELS = {
    "parakeet:v3": LocalModel(
        "parakeet-tdt-0.6b-v3-int8",
        "istupakov/parakeet-tdt-0.6b-v3-onnx",
        "36f28a2de19134f6ff12d6fe9da639041b92ae7f",
        {
            "config.json": ("config.json", 131, "7bca5613d27a6afbd685bc7fed04a216e75370c5e62db1d14dbd97bbdc8b29cd"),
            "vocab.txt": ("vocab.txt", 93939, "d58544679ea4bc6ac563d1f545eb7d474bd6cfa467f0a6e2c1dc1c7d37e3c35d"),
            "decoder_joint-model.int8.onnx": (
                "decoder_joint-model.int8.onnx",
                18202004,
                "eea7483ee3d1a30375daedc8ed83e3960c91b098812127a0d99d1c8977667a70",
            ),
            "encoder-model.int8.onnx": (
                "encoder-model.int8.onnx",
                652183999,
                "6139d2fa7e1b086097b277c7149725edbab89cc7c7ae64b23c741be4055aff09",
            ),
        },
        "nemo-conformer-tdt",
        "int8",
    ),
    # The int8 encoder invents text on CPUs without VNNI, so this
    # pairs the full-precision encoder with the int8 decoder.
    "canary:180m-flash": LocalModel(
        "canary-180m-flash-mix",
        "istupakov/canary-180m-flash-onnx",
        "a9b578f6113a23995e1e75224ead44db1582e74b",
        {
            "config.json": ("config.json", 193, "9aaa81c1b2c812b338e9ad4fbe008ce5e8f0dea54adcf7730b5409af0e494734"),
            "vocab.txt": ("vocab.txt", 53555, "2dae6fc7815f9640645e0c765522b278ee0cef49b482d91f6913e334628d3e77"),
            "decoder-model.mix.onnx": (
                "decoder-model.int8.onnx",
                85218444,
                "e606b2a5560c1d6f2438c81bca47788ba2a23fa084d2175bb3671d164dc80a2a",
            ),
            "encoder-model.mix.onnx": (
                "encoder-model.onnx",
                497039619,
                "412ba7a5e2c8c4b925ac3a3d7c2447e631c4d19c7908311a0709c3db36eb051f",
            ),
        },
        "nemo-conformer-aed",
        "mix",
        ("en", "de", "es", "fr"),
    ),
    "whisper:small": LocalModel(
        "whisper-small-quantized",
        "onnx-community/whisper-small",
        "36050c46d777d46dc4b5f43f6d90574fc38f8732",
        {
            "config.json": ("config.json", 2227, "457854d452f17661e197d74aee12b8e74fb75ba30ebfaa7426d0d61ea1e08a18"),
            "vocab.json": ("vocab.json", 1036584, "50d6a919f0a0601d56a04eb583c780d18553aa388254ba3158eb6a00f13e2c1a"),
            "added_tokens.json": (
                "added_tokens.json",
                34604,
                "9715fd2243b6f06a5858b5e32950d2853f73dd5bc201aafcf76f5082a2d8acd1",
            ),
            "encoder_model_quantized.onnx": (
                "onnx/encoder_model_quantized.onnx",
                92326160,
                "a43a83f3c5361cd591cfa7c36f14b43cf7cb22f47a415cc14a8d557be800fa92",
            ),
            "decoder_model_merged_quantized.onnx": (
                "onnx/decoder_model_merged_quantized.onnx",
                156750845,
                "ec07c3cbb64172c39791e26ee870a65ac22b458c36722bfe2776b3dbf741e0c9",
            ),
        },
        "whisper",
        "quantized",
    ),
    "whisper:turbo": LocalModel(
        "whisper-large-v3-turbo-quantized",
        "onnx-community/whisper-large-v3-turbo",
        "360ebcde2559d60bb474678be3c1de9ef347d01a",
        {
            "config.json": ("config.json", 1332, "35cd83669f75bc2867f3b3a4461850392d5e308cd6ea951c3700539883c28df1"),
            "vocab.json": ("vocab.json", 1036558, "e2aa043ef015641d363d8288e7c241c85e36a5c761fb303598e0710233344387"),
            "added_tokens.json": (
                "added_tokens.json",
                34648,
                "3c51f66c4c21f9e126970078f11ae77a78c74aee8df606ee9daba86e467108e0",
            ),
            "encoder_model_quantized.onnx": (
                "onnx/encoder_model_quantized.onnx",
                644822195,
                "d2f853dc3254fdc0079f55dd4433ea716ac98ec5574d3b475f288f2a77cebba9",
            ),
            "decoder_model_merged_quantized.onnx": (
                "onnx/decoder_model_merged_quantized.onnx",
                439936716,
                "61481bd3be3a445d5a4b9070e8f8b2c6cc4fbbbbdc9f0e7ed048a132b8b84e0d",
            ),
        },
        "whisper",
        "quantized",
    ),
}
DEFAULT = "parakeet:v3"


def is_local(spec: str) -> bool:
    return spec in MODELS


def models_root() -> Path:
    home = Path(os.environ.get("LOCALAPPDATA") or Path.home() / "AppData" / "Local")
    if sys.platform == "win32":
        if not home.is_absolute():
            raise LocalSpeechError("Check your Local AppData folder in Windows.")
        return home / "Parachuting" / "models"
    return Path.home() / ".parachuting" / "models"


def model_dir(spec: str) -> Path:
    folder = models_root() / MODELS[spec].folder
    # Both writes and removal must stay in the app-owned model folder.
    for path in (folder.parent.parent, folder.parent, folder):
        if path.is_symlink() or (hasattr(path, "is_junction") and path.is_junction()):
            raise LocalSpeechError("The speech model folder cannot be a link or junction.")
    return folder


def runtime_available() -> bool:
    """Check optional packages without loading native libraries in the UI helper."""
    return all(importlib.util.find_spec(pkg) is not None for pkg in ("numpy", "onnx_asr", "onnxruntime"))


def problem(spec: str) -> str | None:
    """Report missing prerequisites without opening audio or starting a download."""
    if not is_local(spec):
        return "Unknown local speech model."
    if not runtime_available():
        return "This installation lacks the local speech runtime. Use Windows dictation or install local speech support."
    if not installed(spec):
        return f"Download {spec} before using it for dictation."
    return None


def installed(spec: str) -> bool:
    """Fast size check for the picker. Model loading also verifies file hashes."""
    folder = model_dir(spec)
    try:
        for name, (_, size, _) in MODELS[spec].files.items():
            path = folder / name
            if path.is_symlink() or not path.is_file() or path.stat().st_size != size:
                return False
        return True
    except OSError:
        return False


def _verified(path: Path, size: int, sha: str) -> bool:
    if path.is_symlink() or not path.is_file() or path.stat().st_size != size:
        return False
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest() == sha


def install(spec: str, progress: Callable[[float], None] = lambda _: None) -> Path:
    """Explicitly download from Hugging Face. Progress ranges from 0 to 1.

    Repeating this call reuses verified files. Partial files never replace
    a working copy, even when the process is interrupted.
    """
    model = MODELS[spec]
    folder = model_dir(spec)
    total = sum(size for _, size, _ in model.files.values())
    done = 0
    try:
        folder.mkdir(parents=True, exist_ok=True)
        with httpx.Client(follow_redirects=True, timeout=30.0) as client:
            for name, (remote, size, sha) in model.files.items():
                target = folder / name
                if not _verified(target, size, sha):
                    url = f"https://huggingface.co/{model.repo}/resolve/{model.revision}/{remote}"
                    with client.stream("GET", url) as response:
                        response.raise_for_status()
                        digest = hashlib.sha256()
                        got = 0
                        fd, temp = tempfile.mkstemp(prefix=name + ".", suffix=".part", dir=folder)
                        try:
                            with os.fdopen(fd, "wb") as out:
                                for chunk in response.iter_bytes(CHUNK):
                                    got += len(chunk)
                                    if got > size:
                                        raise LocalSpeechError(f"Unexpected download size for {name}.")
                                    out.write(chunk)
                                    digest.update(chunk)
                                    if got < size:
                                        progress((done + got) / total)
                            if got != size or digest.hexdigest() != sha:
                                raise LocalSpeechError(f"Could not verify {name}. Download it again.")
                            os.replace(temp, target)
                        finally:
                            Path(temp).unlink(missing_ok=True)
                done += size
                progress(done / total)
    except httpx.HTTPError as exc:
        raise LocalSpeechError("Model download failed. Check your connection and try again.") from exc
    except OSError as exc:
        raise LocalSpeechError("Cannot save the model. Check free space and folder permissions.") from exc
    return folder


def remove(spec: str) -> None:
    """Remove only the named model files, preserving unrelated files and downloads."""
    folder = model_dir(spec)
    try:
        for name in MODELS[spec].files:
            (folder / name).unlink(missing_ok=True)
        if folder.is_dir() and not any(folder.iterdir()):
            folder.rmdir()
    except OSError as exc:
        raise LocalSpeechError("Cannot remove the speech model. Close other sessions and try again.") from exc


def language(supported: tuple[str, ...]) -> str:
    """Choose the current system language when supported, otherwise English."""
    system = locale.getlocale()[0] or ""
    if sys.platform == "win32":
        import ctypes

        name = ctypes.create_unicode_buffer(85)
        if ctypes.windll.kernel32.GetUserDefaultLocaleName(name, len(name)):
            system = name.value
    code = system.replace("_", "-").split("-")[0].lower()
    return code if code in supported else supported[0]


class Model:
    def __init__(self, spec: str):
        import numpy as np
        import onnx_asr
        import onnxruntime as ort

        m = MODELS[spec]
        folder = model_dir(spec)
        if not all(_verified(folder / name, size, sha) for name, (_, size, sha) in m.files.items()):
            raise LocalSpeechError(f"Could not verify {spec}. Download it again.")
        opts = ort.SessionOptions()
        opts.intra_op_num_threads = min(THREADS, os.cpu_count() or 1)
        opts.log_severity_level = 3
        self.np, self.spec = np, spec
        self.options = {"language": language(m.languages)} if m.languages else {}
        self.asr = onnx_asr.load_model(
            m.kind, str(folder), quantization=m.variant, sess_options=opts, providers=["CPUExecutionProvider"]
        )

    def transcribe(self, pcm: bytes, rate: int, language_hint: str = "") -> str:
        if rate <= 0:
            raise LocalSpeechError("The microphone sample rate must be positive.")
        np = self.np
        wave = np.frombuffer(pcm[: len(pcm) // 2 * 2], np.int16).astype(np.float32) / 32768
        if rate != RATE and len(wave):
            at = np.arange(int(len(wave) * RATE / rate)) * rate / RATE
            wave = np.interp(at, np.arange(len(wave)), wave).astype(np.float32)
        if len(wave) < RATE // 10:
            return ""
        # The loaded model is shared. Override its default only for this utterance.
        options = {"language": language_hint} if language_hint in MODELS[self.spec].languages else self.options
        # Whisper has a 30-second input window. Cut long recordings near
        # a pause and keep both sides of every cut, including the tail.
        parts = []
        while len(wave) > 30 * RATE:
            frame = RATE // 20
            search = wave[20 * RATE : 29 * RATE].reshape(-1, frame)
            quietest = int(np.argmin(np.mean(search * search, axis=1)))
            cut = 20 * RATE + quietest * frame + frame // 2
            parts.append(self.asr.recognize(wave[:cut], sample_rate=RATE, **options))
            wave = wave[cut:]
        parts.append(self.asr.recognize(wave, sample_rate=RATE, **options))
        return " ".join(part.strip() for part in parts if part.strip())


_model: Model | None = None
_lock = threading.Lock()  # one load, and one utterance at a time


def _run(spec: str, pcm: bytes | None, rate: int = RATE, language_hint: str = "") -> str:
    global _model
    with _lock:
        if _model is None or _model.spec != spec:
            if why := problem(spec):
                raise LocalSpeechError(why)
            _model = None  # free the other one first
            _model = Model(spec)
        return _model.transcribe(pcm, rate, language_hint) if pcm is not None else ""


class LocalTranscription:
    def __init__(self, spec: str, language_hint: str = ""):
        self.name = spec
        self.language_hint = language_hint.replace("_", "-").split("-")[0].lower()
        self.last_ms = 0.0

    async def warm(self) -> None:
        """Load the model now (seconds), so the first request does not wait."""
        await asyncio.to_thread(_run, self.name, None)

    async def transcribe(self, pcm: bytes, rate: int) -> str:
        t0 = time.perf_counter()
        text = await asyncio.to_thread(_run, self.name, pcm, rate, self.language_hint)
        self.last_ms = (time.perf_counter() - t0) * 1000
        return text
