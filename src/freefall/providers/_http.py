"""Small shared HTTP helpers for adapters (httpx only, no vendor SDKs)."""
from __future__ import annotations

import ipaddress
import json
from typing import Any, AsyncIterator

import httpx

from .base import IncompleteResponse, ProviderError, StreamTiming

DEFAULT_TIMEOUT = httpx.Timeout(connect=10.0, read=60.0, write=30.0, pool=10.0)
USER_AGENT = "freefall/0.1"

_clients: dict[str, httpx.AsyncClient] = {}


def _loopback(base_url: str) -> bool:
    host = httpx.URL(base_url).host
    if host.rstrip(".").lower() == "localhost":
        return True
    try:
        return ipaddress.ip_address(host).is_loopback
    except ValueError:
        return False


def client(base_url: str = "") -> httpx.AsyncClient:
    """One pooled client per base URL so TLS sessions are reused across turns."""
    c = _clients.get(base_url)
    if c is None or c.is_closed:
        # A local vision request may include a screenshot without a cloud prompt.
        c = httpx.AsyncClient(
            timeout=DEFAULT_TIMEOUT, headers={"user-agent": USER_AGENT}, trust_env=not _loopback(base_url)
        )
        _clients[base_url] = c
    return c


def _request_client(url: str, base_url: str) -> httpx.AsyncClient:
    # Derive proxy policy from the destination even when an adapter omits its pool key.
    if base_url and _loopback(url) == _loopback(base_url):
        return client(base_url)
    origin = httpx.URL(url).copy_with(username="", password="", path="", query=None, fragment=None)
    return client(str(origin))


async def aclose_all() -> None:
    for c in list(_clients.values()):
        await c.aclose()
    _clients.clear()


def _safe_error_text(body: bytes, limit: int = 400) -> str:
    """Error message only. Drops account ids and other echoed fields."""
    text = body.decode("utf-8", "replace")
    try:
        data = json.loads(text)
        err = data.get("error", data) if isinstance(data, dict) else data
        if isinstance(err, dict):
            text = str(err.get("message") or err.get("type") or err.get("status") or err)
        elif isinstance(err, list) and err and isinstance(err[0], dict):
            text = str(err[0].get("error", {}).get("message", err[0]))
        else:
            text = str(err)
    except (ValueError, AttributeError):
        pass
    return text[:limit]


async def sse_json(
    url: str,
    *,
    headers: dict[str, str],
    payload: dict[str, Any],
    timing: StreamTiming | None = None,
    base_url: str = "",
) -> AsyncIterator[dict[str, Any]]:
    """POST `payload` and yield each SSE `data:` JSON object as it arrives."""
    c = _request_client(url, base_url)
    async with c.stream("POST", url, headers=headers, json=payload) as resp:
        if timing:
            timing.mark_headers()
        if resp.status_code >= 400:
            body = await resp.aread()
            raise ProviderError(f"HTTP {resp.status_code} from {httpx.URL(url).host}: {_safe_error_text(body)}")
        async for line in resp.aiter_lines():
            if not line or line.startswith(":"):
                continue
            if line.startswith("data:"):
                data = line[5:].strip()
                if data == "[DONE]":
                    break
                try:
                    event = json.loads(data)
                except json.JSONDecodeError as exc:
                    raise IncompleteResponse() from exc
                if not isinstance(event, dict):
                    raise IncompleteResponse()
                yield event


async def post_json(
    url: str, *, headers: dict[str, str], payload: dict[str, Any], base_url: str = "", timeout: float | None = None
) -> dict[str, Any]:
    c = _request_client(url, base_url)
    resp = await c.post(url, headers=headers, json=payload, timeout=timeout or DEFAULT_TIMEOUT)
    if resp.status_code >= 400:
        raise ProviderError(f"HTTP {resp.status_code} from {httpx.URL(url).host}: {_safe_error_text(resp.content)}")
    return resp.json()
