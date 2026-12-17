"""Per-run bridge from the streaming planner to an acknowledging client."""

import sys
import uuid
from contextlib import contextmanager
from io import BytesIO

from PIL import Image
from ..act.quartz import DryRunBackend
from ..act.executor import Executor, ExecResult
from ..brain.loop import Brain
from ..clock import ActionTiming
from ..commands import MUTATING, POINTER, Command, parse_line
from ..safety.gate import SafetyGate


def target(cmd, frame):
    if cmd.verb not in POINTER:
        return None
    a = cmd.args
    return dict(
        x=a.get("x", a.get("x1")),
        y=a.get("y", a.get("y1")),
        display=frame.meta.get("display", 0),
    )


def stale(cmd, frame, latest, now):
    point = target(cmd, frame)
    if not point or latest is frame or now - frame.t <= 1.5:
        return False
    if (frame.width, frame.height, frame.meta.get("display")) != (
        latest.width,
        latest.height,
        latest.meta.get("display"),
    ):
        return True
    if frame.jpeg == latest.jpeg:
        return False
    x, y = point["x"], point["y"]
    u, v = cmd.args.get("x2", x), cmd.args.get("y2", y)
    box = (min(x, u) - 8, min(y, v) - 8, max(x, u) + 9, max(y, v) + 9)

    def pixels(f):
        with Image.open(BytesIO(f.jpeg)) as im:
            return im.crop(box).tobytes()

    return pixels(frame) != pixels(latest)


class WireGate(SafetyGate):
    def __init__(self, session, decider):
        self.s = session
        cfg = session.cfg
        super().__init__(
            decider,
            live=session.mode != "dry-run",
            confirm=self.ask,
            threshold=cfg.risk_threshold,
            timeout_s=cfg.risk_timeout_s,
        )

        self.held = session.held

    async def ask(self, cmd, verdict):
        s = self.s
        key = uuid.uuid4().hex
        await s.label("Waiting for you")
        approved = await s.request(
            key,
            "confirm.request",
            60,
            confirm_id=key,
            cmd_id=s.cmd_id,
            summary=cmd.raw + (" (held: " + ", ".join(sorted(self.held)) + ")" if self.held else ""),
            countdown_s=60,
        )
        await s.label("Working")
        return approved is True

    async def finalize(self, cmd, v):
        v = self.ordered_verdict(cmd, v)
        s = self.s
        await s.emit(
            "computer.safety.finished",
            cmd_id=s.cmd_id,
            outcome="block" if v.action == "deny" else v.action,
            risk=v.risk,
            reason=v.reason,
        )
        return await super().finalize(cmd, v)


class DryRunOnly(ValueError):
    """A scripted (fake:) planner asked to act outside dry-run."""

    MESSAGE = ("The Demo model is scripted and runs in dry-run only. "
               "Switch to Dry-run, or pick a real model for Background or Drive.")

    def __init__(self, message: str = MESSAGE):
        super().__init__(message)


SCRIPTED_VENDORS = {"fake"}


def scripted(spec: str | None) -> bool:
    """True for providers that replay a fixed script instead of looking at the screen."""
    return (spec or "").partition(":")[0].strip().lower() in SCRIPTED_VENDORS


class WireSink(Executor):
    def __init__(self, session, scripted=False):
        super().__init__(DryRunBackend(), session.clock)
        self.s = session
        self.mode = session.mode
        # Set when a scripted planner drives this sink: its lines never leave dry-run.
        self.scripted = scripted

    async def execute(self, cmd, frame):
        s = self.s
        if self.scripted and not s.scripted_ok(s.mode):
            return ExecResult(cmd, error="dry_run_only")
        if cmd.verb == "say":
            await s.emit("say", text=cmd.args["text"])
        if cmd.verb in ("task", "note"):
            await s.publish_tasks()
        if s.local:
            return await super().execute(cmd, frame)
        if s.mode != self.mode:
            raise ValueError("mode changed during action")
        s.validate_mode(self.mode)
        if stale(cmd, frame, s.ring.newest(), s.clock.now()):
            return ExecResult(cmd, error="stale_target")
        if cmd.verb == "inspect":
            await s.emit(
                "ink.draw", shape="rect", params=cmd.args, color="#4285ff", ttl_ms=1200
            )
        item = dict(
            cmd_id=s.cmd_id,
            line=cmd.raw,
            seq=frame.seq,
            frame_seq=frame.seq,
            mode=self.mode,
        )
        if point := target(cmd, frame):
            item["target"] = point
        await s.label("Working")
        reply = await s.request(s.cmd_id, "computer.commands", 30, cmds=[item])
        if not reply or reply.get("ok") is not True:
            return ExecResult(
                cmd, error=(reply or {}).get("error") or "no acknowledgement"
            )
        if cmd.verb in MUTATING:
            s.acted.append((s.clock.now(), cmd.verb, cmd.raw))
        return ExecResult(cmd, posted_t=s.clock.now())


@contextmanager
def _acting_session(dry_run: bool):
    """Match the Windows desktop lease. The kernel removes it on last close, even after a crash."""
    if dry_run or sys.platform != "win32":
        yield
        return

    import win32api
    import win32con
    import ctypes
    from ctypes import wintypes
    import win32security

    token = win32security.OpenProcessToken(win32api.GetCurrentProcess(), win32con.TOKEN_QUERY)
    try:
        sid = win32security.GetTokenInformation(token, win32security.TokenUser)[0]
        name = "Local\\Parachuting.Acting." + win32security.ConvertSidToStringSid(sid)
    finally:
        token.Close()
    # ctypes snapshots the thread's last-error value at the native call boundary.
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    create = kernel.CreateEventW
    create.argtypes = (wintypes.LPVOID, wintypes.BOOL, wintypes.BOOL, wintypes.LPCWSTR)
    create.restype = wintypes.HANDLE
    close = kernel.CloseHandle
    close.argtypes = (wintypes.HANDLE,)
    close.restype = wintypes.BOOL
    handle = create(None, True, False, name)
    error = ctypes.get_last_error()
    if not handle:
        raise ctypes.WinError(error)
    try:
        if error == 183:  # ERROR_ALREADY_EXISTS
            raise ValueError("Another Parachuting task controls input. Stop it or use Preview.")
        yield
    finally:
        if not close(handle):
            raise ctypes.WinError(ctypes.get_last_error())


class SessionBrain(Brain):
    async def _dispatch(self, cmd, timing, frame, assessment=None):
        if cmd.verb == "point":
            # Not sent to the client: the pointer lane returns lines, and each
            # one comes back through this method (cmd id, gate, client ack).
            return await Brain._dispatch(self, cmd, timing, frame, assessment)
        s = self.executor.s
        if self.interrupted.is_set() or self.killswitch.stopped:
            if assessment:
                assessment.cancel()
            return
        if not s.local:
            self.executor.held.keys = list(s.state.get("held", []))
        s.serial += 1
        s.cmd_id = f"c_{s.serial:012d}"
        await s.emit("computer.safety.started", cmd_id=s.cmd_id)
        await super()._dispatch(cmd, timing, frame, assessment)
        timing.extra["cmd_id"] = s.cmd_id
        await self.report(timing)
        error = timing.extra.get("error")
        if error or timing.extra.get("verdict") == "deny":
            self._done_summary = None
            self.interrupt("command rejected")
            if error == "stale_target":
                if not await s.ring.wait_for(lambda f: f.seq > frame.seq, 5):
                    self.killswitch.trigger("no fresh frame")
            else:
                self.killswitch.trigger("command failed or denied")

    async def report(self, timing):
        c = timing.clocks()
        await self.executor.s.emit(
            "clock.report",
            cmd_id=timing.extra["cmd_id"],
            obs=c["observation"],
            net=c["transport"],
            inf=c["inference"],
            line=c["line"],
            disp=c["dispatch"],
            app=c["app_response"],
            fb=c["feedback"],
        )

    async def report_updates(self):
        """Re-send clocks that gained app response or feedback since."""
        for t in self.timings:
            if t.app_response_t is not None and t.extra.get("reported") != (
                t.app_response_t,
                t.feedback_t,
            ):
                await self.report(t)
                t.extra["reported"] = (t.app_response_t, t.feedback_t)

    async def _turn(self, turn):
        result = await super()._turn(turn)
        await self.report_updates()
        return result

    async def run(self, task):
        with _acting_session(self.cfg.dry_run):
            result = await super().run(task)
        await self.report_updates()
        return result

    async def raw(self, lines, *, resolve=None):
        with _acting_session(self.cfg.dry_run):
            if resolve is None:
                return await self._run_batch(lines)
            # Resolve each Live target against the latest frame, without
            # releasing the input lease between lines of a single tool call.
            for line in lines:
                resolved, error = await resolve(line.strip())
                if error:
                    return [*self.confirmed, "error: " + error]
                count = len(self.confirmed)
                await self._run_batch([resolved])
                if len(self.confirmed) == count:
                    return [*self.confirmed, "error: no result"]
                if self.interrupted.is_set() or self.killswitch.stopped or any(
                    word in self.confirmed[-1] for word in ("denied", "error", "skipped", "busy")
                ):
                    break
            return self.confirmed

    async def _run_batch(self, lines):
        frame = self.ring.newest()
        if not frame or not lines:
            raise ValueError("need a frame and at least one command")
        commands = [
            parse_line(line, width=frame.width, height=frame.height) for line in lines
        ]
        if any(
            not isinstance(c, Command) or "\n" in line or "\r" in line
            for c, line in zip(commands, lines)
        ):
            raise ValueError("invalid command batch")
        self.task = "Direct commands"
        for i, cmd in enumerate(commands, 1):
            t = self.clock.now()
            await self._dispatch(
                cmd, ActionTiming(1, i, cmd.raw, frame.t, t, t, t, t), frame
            )
            if self.interrupted.is_set() or self.timings[-1].extra["verdict"] == "deny":
                break
        return self.confirmed
