# Parachuting for Windows — Code Review & Improvement TODO

This TODO is based on a full review of the Windows adaptation (`windows/`, `src/freefall/windows.py`, `pyproject.toml`, `README.md`, and the inherited upstream `src/freefall/` engine from `walidboulanouar/freefall`).

Overall, the native C#/WPF shell (`windows/Program.cs`, `windows/Controls.cs`, `windows/Voice.cs`, `windows/Setup.cs`) has strong security hygiene (per-action human approval, TOCTOU window/PID/start-time checks, password-field exclusion, per-monitor DPI awareness, and pinned embedded Python checksums). However, it currently operates as a minimal turn-based wrapper around only `freefall.providers` and `freefall.commands`, leaving several concrete bugs, UX bottlenecks, and unported upstream capabilities.

---

## P0 — Bugs & Correctness Fixes

- [ ] **Fix Backspace / Delete key mapping mismatch** (`src/freefall/act/keys.py:36`, `src/freefall/windows.py:93`, `windows/Controls.cs:337-341`)
  - `keys.py` uses macOS aliases (`"backspace": "delete"`, `"del": "forwarddelete"`). When a model outputs `press backspace`, `parse_all()` normalizes it to `"delete"`, which `Controls.cs` maps to `VK_DELETE` (46, forward delete) instead of `VK_BACK` (8, Backspace). Meanwhile `press del` becomes `"forwarddelete"`, which is rejected as `"Unsupported key or mode."`
  - Fix by introducing Windows-specific key normalization or mapping `"delete"` -> `VK_BACK` and `"forwarddelete"` -> `VK_DELETE` in `windows.py` / `Controls.cs`.
- [ ] **Support modifier key combos in Drive mode** (`src/freefall/windows.py:93`, `windows/Controls.cs:337-341, 379`)
  - `windows.py` joins multi-key presses with `+` (e.g., `control+a`, `control+c`, `shift+tab`), but `Controls.cs` looks up the joined string as a single key in `Keys` and rejects all combinations.
  - Parse `+`-separated chords in `Controls.cs`, send modifier `KEY_DOWN` -> main key `DOWN/UP` -> modifier `KEY_UP` in reverse order, and explicitly block dangerous OS-level chords (e.g., `Ctrl+Alt+Del`, `Win+L`, `Alt+F4` unless explicitly approved).
- [ ] **Replace byte-exact JPEG comparison in pre-execution change check** (`windows/Program.cs:298`)
  - `Desktop.Capture(hwnd) != jpeg` compares full base64 JPEG strings for exact equality. Any blinking text cursor, clock tick, hover state, or animation aborts the approved action.
  - Replace with a fast perceptual/thumbnail mean-absolute-difference check (similar to `src/freefall/capture/gate.py`'s `ChangeGate`) or compare a tight bounding region around `(x, y)` with a small tolerance threshold.
- [ ] **Expose `Edit` control bounding centers (not values) in `Desktop.Inspect()`** (`windows/Controls.cs:227-237`)
  - `Inspect()` skips `ControlType.Edit`, `Document`, and `Text` controls completely. In **Background** mode, the model is instructed to output `type X Y "text"` targeting an edit field, yet it never receives the UIA coordinates of edit fields and must guess from pixels.
  - Include `Edit` control types, labels (`Name`), and center coordinates in `Inspect()` while continuing to exclude `ValuePattern` contents and `IsPassword` fields.
- [ ] **Fix `SendInput` absolute coordinate rounding & strict cursor equality** (`windows/Controls.cs:396-399`, `src/freefall/windows.py:57, 88, 92`)
  - Use `round()` instead of `int()` truncation when scaling coordinates between frame space and physical window pixels in `windows.py`.
  - In `Controls.cs:396`, Win32 `MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK` maps `0..65535` across `w - 1` / `ht - 1`. Checking exact `cursor == p` can fail by 1px on multi-monitor or fractional DPI setups; allow a 1px tolerance or verify `Math.Abs(cursor.X - p.X) <= 1 && Math.Abs(cursor.Y - p.Y) <= 1`.
- [ ] **Use `DWMWA_EXTENDED_FRAME_BOUNDS` vs `GetWindowRect` awareness** (`windows/Controls.cs:130-138`)
  - On Windows 10/11, `GetWindowRect` includes invisible ~7px DWM resize shadows on left/right/bottom, which can skew visual alignment with `PrintWindow` or `WindowFromPoint`. Verify alignment and handle `PrintWindow` fallback (e.g., Windows.Graphics.Capture) for hardware-accelerated / Chromium / UWP windows where `PrintWindow(..., PW_RENDERFULLCONTENT)` renders black.
- [ ] **Avoid rejecting intentionally solid-color windows as "blank"** (`windows/Controls.cs:163-168`)
  - Sampling pixels and failing if all samples match `(0, 0)` rejects empty Notepad windows or blank canvases. Differentiate an all-black failed `PrintWindow` capture from a valid light/solid client area (or check `DwmGetWindowAttribute` / client rect).
- [ ] **Do not block the WPF UI thread reading `stdin` in `--review` MCP mode** (`windows/Program.cs:138`)
  - `Console.OpenStandardInput().ReadToEnd()` runs synchronously inside `win.Loaded`. Move it to `Task.Run(...)` so the window remains responsive if the MCP client delays closing stdin.
- [ ] **Surface planner errors and `stderr` diagnostics** (`src/freefall/windows.py:132-133`, `windows/Program.cs:192`)
  - `windows.py` catches all `Exception`s and discards details behind `"Planner unavailable. Check model, service and access."`, and `Program.cs` discards `proc.StandardError`.
  - Return sanitized, actionable error categories (connection refused, auth 401/403, model not found, timeout, rate limit) and write detailed diagnostics to a local log file under `%LOCALAPPDATA%\Parachuting\logs\` (redacting secrets/frames).

---

## P1 — Core Capabilities & UX Improvements

- [ ] **Expand Background mode UI Automation patterns** (`windows/Controls.cs:294-334`)
  - Currently Background mode only supports `InvokePattern` (buttons), vertical `ScrollPattern`, and `ValuePattern` (`Edit`).
  - Add `TogglePattern` (checkboxes/switches), `SelectionItemPattern` (tabs, radio buttons, list items), `ExpandCollapsePattern` (dropdowns, tree nodes), and horizontal scrolling (`HorizontallyScrollable`).
- [ ] **Improve UIA tree traversal budget and strategy** (`windows/Controls.cs:268`)
  - `Inspect()` uses a DFS `budget = 160` from the window root. In Electron/browser/Office windows, the first 160 nodes are consumed by titlebars and toolbars before reaching the main document/content area.
  - Switch to breadth-first search (BFS) or prioritize interactive control types (`Button`, `Edit`, `CheckBox`, `ComboBox`, `TabItem`, `MenuItem`, `Hyperlink`) with a configurable/higher budget.
- [ ] **Support richer Drive actions** (`src/freefall/windows.py:80-93`, `windows/Controls.cs:371-403`)
  - Add `double` (double-click), right-click (`button="right"`), `drag`, `move` (hover for menus/tooltips), and horizontal scroll (`MOUSEEVENTF_HWHEEL`, `0x01000`).
- [ ] **Eliminate per-step Python process startup overhead** (`windows/Program.cs:175-197`)
  - Currently `Think()` spawns a fresh `runtime\python.exe -m freefall.windows` process on every single step of a task, paying full interpreter + `httpx`/`PIL`/`pydantic` import cost and tearing down HTTP connections each turn.
  - Keep a long-lived background Python worker over stdio JSON-lines (or connect to `freefall.server` over loopback WebSocket) to reuse imports and HTTP keep-alive pools.
- [ ] **Pause the 4-minute task timeout while waiting for human approval** (`windows/Program.cs:258, 287-292`)
  - `CancellationTokenSource(TimeSpan.FromMinutes(4))` ticks down while the user is reviewing a screenshot. Use a per-step timeout for model inference/execution instead of expiring while waiting on the user.
- [ ] **Upgrade the review & target preview UI** (`windows/Panel.xaml:49-53`, `windows/Program.cs:50, 198-215`)
  - Preserve the currently selected window (`hwnd`) when clicking **Refresh** if it is still open, instead of resetting `Target.SelectedIndex = -1`.
  - Add a zoomed crop inset around `(plan.x, plan.y)` (or click-to-expand preview) so users can actually read small targets on 1440p/4K windows instead of squinting at a `MaxHeight="200"` thumbnail.
  - Add keyboard shortcuts: `Ctrl+Enter` to Run from the Request box, `Enter`/`Y` to Approve once during review, and an option to increase/configure the hardcoded 8-step cap.
- [ ] **Persist user preferences and discover local models** (`windows/Program.cs:97-105`, `src/freefall/windows.py:28-29`)
  - Save last-used provider, model, and mode in `%LOCALAPPDATA%\Parachuting\settings.json`.
  - Query Ollama (`GET /api/tags`) and LM Studio (`GET /v1/models`) to populate a model dropdown instead of requiring manual typing.
  - Allow opt-in custom base URLs (e.g., for LAN Ollama/vLLM servers) with an explicit UI warning rather than hard-blocking `FREEFALL_*_BASE_URL`.
- [ ] **Add a modern Speech-to-Text option beyond legacy Windows SAPI 5** (`windows/Voice.cs`)
  - `System.Speech.Recognition.SpeechRecognitionEngine` has low accuracy and fails if legacy Windows Speech Recognition packs aren't installed.
  - Offer pluggable STT using local Whisper (`whisper.cpp` / `faster-whisper`) or the already-bundled `src/freefall/audio/` pipeline (VAD + OpenAI/Deepgram STT) with a microphone device selector.

---

## P2 — Parity with Upstream `walidboulanouar/freefall`

- [ ] **Port core platform adapters so the full `freefall` CLI & engine work on Windows**
  - Currently `freefall.cli` (`freefall doctor`, `freefall run --live`, `freefall serve`) fails on Windows because core modules still import macOS frameworks:
    - `src/freefall/capture/displays.py`: Replace Quartz `CGGetActiveDisplayList` / `CGEventGetLocation` with Win32 `EnumDisplayMonitors` + `GetMonitorInfo` + `GetDpiForMonitor` + `GetCursorPos`.
    - `src/freefall/act/quartz.py`: Add a `Win32Backend` (`SendInput`) alongside `QuartzBackend` and select by `sys.platform`.
    - `src/freefall/act/ax.py`: Add a Windows UI Automation backend alongside macOS `ApplicationServices`.
    - `src/freefall/act/interrupt.py`: Add a low-level Win32 hook (`WH_KEYBOARD_LL` / `WH_MOUSE_LL`) to detect real user input and `Esc x2` kill switch, filtering out Parachuting's own `dwExtraInfo` tag.
    - `src/freefall/cli.py`: Update `doctor` (`_perm_checks`) for Windows (DPI, UIA, mic access, elevated-window UIPI warning) instead of `Quartz`/`AVFoundation`.
    - `src/freefall/brain/prompt.py` & `src/freefall/live/agent.py`: Parameterize OS-specific instructions (`Ctrl+` vs `Cmd+`, Windows taskbar/Start vs macOS menu bar).
- [ ] **Integrate the native Windows shell with `freefall.server` & full MCP toolset**
  - Upstream Freefall connects its native macOS app to `freefall.server` over WebSocket, unlocking `freefall.brain`, `freefall.live` (Gemini Live / OpenAI Realtime), `freefall.safety.gate` risk scoring, and the full MCP toolset (`freefall_observe`, `freefall_run_task`, `freefall_act`, `freefall_decide`, `freefall_stop`, `freefall_set_mode`).
  - Bridge `Parachuting.exe` to `freefall.server` (reusing the Windows loopback TCP + token control channel already implemented in `src/freefall/server/__init__.py` and `src/freefall/mcp/__init__.py`).

---

## P3 — Testing, Packaging & Hygiene

- [ ] **Add automated tests for the Windows-specific code** (`tests/`)
  - Add pytest coverage for `src/freefall/windows.py`: `step()` provider/model validation, coordinate scaling (both `pixels` and `norm1000`), `Background` vs `Drive` typing syntax, key normalization, error responses, and `serve_mcp()` locking/truncation.
  - Add Windows integration tests (or C# test harness) for `Controls.cs` (window enumeration, `Capture`, `Inspect`, `Walk` password exclusion, `Execute` bounds/validation) and `Voice.cs` state transitions.
- [ ] **Improve installer upgrades, cleanup, and Windows shell polish** (`windows/Setup.cs`, `windows/build.ps1`)
  - Support in-place upgrades in `Setup.cs` (currently fails if install dir or Start Menu shortcut already exists).
  - Wrap `Setup.cs:Extract()` in `try/catch` to delete the `staging` directory if extraction or validation fails.
  - Register a proper per-user uninstaller under `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\Parachuting`.
  - Embed a custom `.ico` application/tray icon and assembly version info (`AssemblyVersion`, `FileDescription`) in `Parachuting.exe` and `ParachutingSetup.exe` instead of `SystemIcons.Application`.
  - Document/support code signing (`signtool.exe`) in `build.ps1` to reduce SmartScreen warnings.
- [ ] **Trim bundle bloat and harden `build.ps1` dependency collection** (`windows/build.ps1`, `pyproject.toml`)
  - `build.ps1:49-54` scrapes `pyproject.toml` with a regex and hardcodes `colorama-0.4.6` and `pywin32-312`. Replace with `importlib.metadata` or a dedicated requirements/lockfile export from the venv so transitive dependencies stay in sync automatically.
  - Stop bundling unused heavy packages (`pywin32`, `sounddevice`) and macOS-only source files (`act/quartz.py`, `bench_live.py`, etc.) into the desktop-only distribution unless they are actually used, reducing the ~36 MB installer size.
  - Fix stale macOS comments/metadata in `pyproject.toml` (`"this tool injects input into your Mac"`) and `src/freefall/__init__.py`.
