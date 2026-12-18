"""Provider contract shared by every model adapter.

A provider streams plain text. The planner releases network commands only
after a successful terminal event. Adapters still yield incremental text
deltas as soon as they arrive and never buffer the whole reply.

Adapter conventions (all providers, including the OpenAI ones):

- Module exposes `create(model: str, config) -> Provider`. `config` is an
  `freefall.config.Config`; use `config.api_key(vendor)` and
  `config.base_url(vendor)` instead of reading env vars directly.
- Set `self.timing` (a `StreamTiming`) at the start of every `stream()` call so
  the brain can split transport time from inference time. Optional: the brain
  falls back to first-token time if it is missing.
- Use httpx directly. No vendor SDKs.
- Network planners set requires_finish, accept a per-call timing
  keyword and set timing.complete only on a successful terminal event.
- Never log or raise with the API key in the message.
"""
from __future__ import annotations

import time
from dataclasses import dataclass, field
from typing import AsyncIterator, Protocol, Sequence, runtime_checkable

from ..types import Frame, Message, ToolSpec

__all__ = [
    "Frame",
    "Message",
    "ToolSpec",
    "Provider",
    "StreamTiming",
    "ProviderError",
    "IncompleteResponse",
    "checked_stream",
    "unreadable_reply",
]


class ProviderError(RuntimeError):
    """Raised for HTTP or protocol errors. Message must not contain secrets."""


def unreadable_reply(exc: BaseException) -> bool:
    """True when Ollama's Qwen tool-call parser aborted an otherwise valid stream."""
    if not isinstance(exc, ProviderError):
        return False
    text = str(exc).lower()
    return "xml syntax error" in text or "tool call parsing failed" in text


class IncompleteResponse(ProviderError):
    """The reply cannot safely be interpreted as executable instructions."""

    def __init__(self):
        super().__init__("Incomplete model reply. Try a shorter task or a model with a larger output limit.")


@dataclass
class StreamTiming:
    """Wall-clock marks (time.monotonic seconds) for one streamed request."""

    request_start: float = field(default_factory=time.monotonic)
    headers_at: float | None = None  # response headers received (transport done)
    first_token_at: float | None = None  # first non-empty text delta
    done_at: float | None = None
    input_tokens: int | None = None
    output_tokens: int | None = None
    # EOF, usage counts and elapsed time cannot establish a complete proposal.
    complete: bool = False

    def mark_headers(self) -> None:
        if self.headers_at is None:
            self.headers_at = time.monotonic()

    def mark_token(self) -> None:
        if self.first_token_at is None:
            self.first_token_at = time.monotonic()

    def mark_done(self) -> None:
        self.done_at = time.monotonic()


@runtime_checkable
class Provider(Protocol):
    name: str  # "openai:gpt-6.1-terra"
    supports_images: bool
    supports_audio_in: bool

    def stream(
        self,
        messages: list[Message],
        *,
        images: Sequence[Frame] = (),
        tools: Sequence[ToolSpec] = (),
        max_tokens: int = 800,
    ) -> AsyncIterator[str]:
        """Yield text deltas. Implemented as `async def ... yield`."""
        ...


async def checked_stream(provider: Provider, messages: list[Message], **options) -> AsyncIterator[str]:
    """Hold action proposals until the adapter confirms the entire turn succeeded."""
    if not getattr(provider, "requires_finish", False):
        async for chunk in provider.stream(messages, **options):
            yield chunk
        return
    # A shared decider can have concurrent requests. Never use another turn's
    # terminal event (or the adapter's mutable last-request diagnostics).
    timing = StreamTiming()
    options["timing"] = timing
    chunks = [chunk async for chunk in provider.stream(messages, **options)]
    reply = "".join(chunks)
    if not timing.complete or not reply.strip():
        raise IncompleteResponse()
    yield reply
