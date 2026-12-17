![Parachuting, a voice and screen assistant for Windows](assets/banner.png)

<h1 align="center">Parachuting for Windows</h1>

<p align="center">
  <strong>Talk, it clicks.</strong><br>
  A free, open-source Windows alternative to OpenAI Skydive.<br>
  Control any window with your voice using OpenAI, Claude, Gemini, OpenRouter, Codex CLI, or local servers (LM Studio, vLLM, llama.cpp, Ollama).
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Platform-Windows%20x64-0078D4?style=flat-square&logo=windows" alt="Windows x64">
  <img src="https://img.shields.io/badge/Voice-Offline%20Whisper%20%2F%20SAPI-28A578?style=flat-square" alt="Offline Voice">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue?style=flat-square" alt="MIT License"></a>
  <a href="https://github.com/pesach/Parachuting/releases/tag/v0.1.0-preview.12"><img src="https://img.shields.io/badge/Release-v0.1.0--preview.12-orange?style=flat-square" alt="Release"></a>
</p>

<p align="center">
  <a href="https://github.com/pesach/Parachuting/releases/tag/v0.1.0-preview.12">⬇️ Download</a> ·
  <a href="#-quick-start">🚀 Quick start</a> ·
  <a href="#-connect-a-model">🧠 Connect a model</a> ·
  <a href="#-voice-dark-mode--shortcuts">🎙️ Voice</a> ·
  <a href="#-live-tools--automation">✨ Live tools</a> ·
  <a href="#-safety--boundaries">🔒 Safety</a> ·
  <a href="#-cli--mcp">⌨️ CLI & MCP</a>
</p>

---

<img align="right" width="330" src="assets/desktop.png" alt="Parachuting native Windows panel">

Pick any open window, hold the orange microphone (or type a request), and Parachuting reads that window to answer questions or propose the next click.

Start by asking **“Where do I change the font?”** or **“Which option is selected?”** — no clicks needed. Before anything happens, Parachuting draws a red target ring and waits for your approval.

| Mode | What it does | Cursor |
| --- | --- | --- |
| 👁️ **Preview** *(default)* | Answers questions and shows the proposed target ring without acting. | Untouched |
| ⚙️ **Background** | Clicks and types via Windows accessibility behind the scenes. | Free |
| 🖱️ **Drive** | Brings the window forward and drives your real mouse and keyboard, one approved step at a time. | Shared |

<br clear="right">

> [!TIP]
> **Try it in 10 seconds with no API key:** On first launch, the built-in tour lets you inspect buttons in any open window (like Calculator) right away.

---

## 🚀 Quick start

1. **Install** — Download the [per-user installer](https://github.com/pesach/Parachuting/releases/download/v0.1.0-preview.12/ParachutingSetup.exe) or [portable ZIP](https://github.com/pesach/Parachuting/releases/download/v0.1.0-preview.12/Parachuting-Windows-x64.zip) *(Windows x64, .NET Framework 4.8; Python is bundled, preview is unsigned)*. See [upgrade & uninstall notes](windows/PACKAGING.md).
2. **Test locally** — Open **Calculator**, pick it in Parachuting, and run the first-launch tour with no account or key.
3. **Connect a model** — Pick a cloud or local provider below, save your key (or keep **Codex CLI · default**), and ask a question in **Preview**.
4. **Go live** — Switch to **Background** or **Drive**, confirm each step with **Approve once**, and stop anytime with **Stop**, **Esc** twice, or **Ctrl+Alt+F9**.

---

## 🧠 Connect a model

Pick any one vision provider below *(cloud API usage may incur provider charges)*:

| Provider | Get an API key | Choose in Parachuting | Example vision model |
| --- | --- | --- | --- |
| **OpenAI** | [OpenAI Platform](https://platform.openai.com/api-keys) | **OpenAI** | [`gpt-4.1-mini`](https://developers.openai.com/api/docs/models/gpt-4.1-mini) |
| **Claude** | [Claude Console](https://platform.claude.com/keys/api-keys) | **Anthropic** | [`claude-sonnet-5-5`](https://platform.claude.com/docs/en/about-claude/models/overview) |
| **Gemini** | [Google AI Studio](https://aistudio.google.dev/apikey) | **Gemini** | [`gemini-3.6-flash`](https://ai.google.dev/gemini-api/docs/models/gemini-3.6-flash) |

1. Open **⚙ → Setup guide** (or **⚙ → Provider and vision model**).
2. Click **Open** to create a key, paste it into the masked field, and click **Save key**.
3. Keys are encrypted per-user in **Windows Credential Manager** and work immediately — no restart needed. *(Environment variables `OPENAI_API_KEY`, `ANTHROPIC_API_KEY`, `GEMINI_API_KEY`, and `OPENROUTER_API_KEY` also work.)*

### Other model options

- 💻 **[Codex CLI](https://developers.openai.com/codex/cli/)** *(default)* — Already signed in with `codex login`? Keep **Codex CLI · default** selected and skip the API key.
- 🌐 **OpenRouter** — Choose **OpenRouter** in Settings, save your key, and enter any vision model ID.
- 🏠 **Local open-source servers** — Choose **LMStudio** (`:1234`), **vLLM** (`:8000`), **Local server** (`:8080` for `llama.cpp` / Unsloth), or **Ollama** (`:11434`). Click **Find loaded models**, or enter any `http://localhost:<port>/v1` or trusted `https://.../v1` URL.

> [!NOTE]
> **Quick connection test:** Open **Calculator**, click **↻** in Parachuting, select **Calculator**, and ask **“Which number is on the display?”** in **Preview**.

---

## 🎙️ Voice, dark mode & shortcuts

<p align="center"><img width="340" src="assets/desktop-dark.png" alt="Parachuting in dark mode"></p>

### Choose your voice engine

Hold the orange microphone, speak, and release. Voice and screen models are completely independent — for example, you can dictate offline with **Whisper Small** or **Parakeet v3** while using Claude, Gemini, OpenAI, or Codex CLI for the screen.

- **Windows · built in** works out of the box with zero downloads (also handles **Hands-free** listening — say *“stop”* to cancel — and WAV files).
- **Whisper Small (`whisper:small`)** is automatically selected as the default when downloaded in `%LOCALAPPDATA%\Parachuting\models`.

| Offline engine (on this PC) | Download | Best for |
| --- | ---: | --- |
| **Windows** *(built-in)* | None | Zero-download setup, hands-free listening, and WAV files. |
| **[Whisper Small](https://huggingface.co/onnx-community/whisper-small)** · `whisper:small` | 250 MB | Fast, accurate multilingual dictation *(auto-default once installed)*. |
| **[Parakeet v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3)** · `parakeet:v3` | 670 MB | High-accuracy offline dictation across 25 European languages. |
| **[Canary Flash](https://huggingface.co/nvidia/canary-180m-flash)** · `canary:180m-flash` | 582 MB | English, German, French, or Spanish (follows Windows language). |
| **[Whisper Turbo](https://huggingface.co/onnx-community/whisper-large-v3-turbo)** · `whisper:turbo` | 1.09 GB | Largest multilingual model if you have the disk space. |

1. Open **⚙ → Speech engine**, pick an offline engine, and click **Download or verify** (SHA-256 verified, runs on CPU).
2. Hold the mic and wait for **Recording** before speaking (up to 60 seconds).
3. Review or edit the transcript, then press **Run**. Offline audio never leaves your PC.

<details>
<summary>☁️ Prefer cloud transcription? (OpenAI, Gemini, DeepSeek)</summary>

| Service | Speech model | Key |
| --- | --- | --- |
| [OpenAI](https://platform.openai.com/docs/guides/speech-to-text) | `openai:gpt-4o-mini-transcribe` | `OPENAI_API_KEY` |
| [Gemini](https://ai.google.dev/gemini-api/docs/audio) | `gemini:gemini-3.5-flash-lite` | `GEMINI_API_KEY` |
| [DeepSeek](https://api-docs.deepseek.com/guides/asr/) | `deepseek:asr` | `DEEPSEEK_API_KEY` |

OpenAI and Gemini share keys with their matching screen providers. The desktop app asks for confirmation before uploading any recording (decline to discard). For the separate session server, pass `--stt <spec>` and configure keys in the server environment.

</details>

### ⌨️ Shortcuts & background tasks

| Shortcut | Action |
| --- | --- |
| **Enter** / **Ctrl+Enter** | Run request *(**Shift+Enter** for a new line)* |
| **Enter** / **Y** | **Approve once** when the review button is focused |
| **Ctrl+Space** | Push-to-talk *(toggle in Settings)* |
| **Esc** twice or **Ctrl+Alt+F9** | Stop immediately |

- **System tray & queue:** Minimize **Preview** or **Background** tasks to keep working in the tray with notifications when input is needed (**Drive** stops on minimize for safety). Queue follow-up tasks while busy, reuse past prompts in **History**, set recurring **Preview-only** schedules, and update via **⚙ → Check for updates**.

---

## ✨ Live tools & automation

> [!NOTE]
> The public binary link above is **Preview 12**. Build from source for Preview 13–14 live media, speculative voice matching, and bounded automation.

Open **Settings → Live tools and automation**. Everything starts off and stops immediately with **Stop**, **Esc** twice, or closing the app.

| Goal | How to use it |
| --- | --- |
| 🖥️ **Stream a window** | Select a window and click **Stream window** (~2 fps local preview, stays active in the tray). |
| 🔍 **Analyze changes** | Choose **Analyze window changes** and confirm the destination. Sends a changed frame at most every 10 s for 15 min (read-only). |
| 📷 **Use the camera** | Choose **Start camera**, then **Review snapshot** to freeze one frame and **Send once** after checking the image. |
| ⚡ **Early button match** | Enable **Find buttons while I speak** to match visible accessible button names locally while you talk. Rechecks before acting. |
| 🗣️ **Approve by voice** | Enable **Approve actions by voice** in Background or Drive and speak the displayed one-time phrase within 20 s. |
| 🤖 **Click on appearance** | In **Background**, pick a supported button (`Refresh`, `Reload`, `Zoom in/out`, `Next/Previous page`, `Play`, `Pause`, `Zero`, `0`), **On appearance**, and a click limit. |
| ⏱️ **Repeat at an interval** | Set interval seconds, **Click limit**, and **Approval duration** (defaults: 10 s, 1 click, 15 min), then review and approve. |

> [!WARNING]
> **Voice approval does not identify the speaker.** Anyone or anything audible to your mic that repeats the displayed phrase can approve a step. Leave it off in shared spaces.

<details>
<summary>📋 Preview 13 improvements & optional server configuration</summary>

- **Take over Drive:** Physical mouse/keyboard input outside the panel interrupts Drive. Choose **Resume** or say *“continue”* in hands-free mode.
- **Slow apps & visual checks:** Saved routines wait briefly for missing buttons; multi-step tasks block repeated identical actions when the window hasn't visibly changed.
- **Mic & privacy checks:** Watch the live input level meter; silent recordings are discarded and quiet recordings warn before cloud upload. Notifications omit window titles, prompts, and replies, and Windows masks detected password fields.
- **Single control session:** Only one Parachuting task can control input per Windows user session (read-only Preview remains available).
- **Optional server configuration:** Permit extra model IDs with `allowed_providers`, `allowed_deciders`, or `allowed_live_providers` (or `FREEFALL_ALLOWED_PROVIDERS`, `FREEFALL_ALLOWED_DECIDERS`, `FREEFALL_ALLOWED_LIVE_PROVIDERS`).

</details>

---

## 🛡️ Guided Preview & privacy

- **Preview → Show me how:** Follow step-by-step highlighted instructions without handing over your mouse. Turn on **Settings → Speak replies on this PC** for local Windows narration.
- **Preview → Ask about this area:** Drag over one region of the selected window and send only that crop and question (skips accessibility labels and history).
- **Settings → Never share:** Block any app's executable from capture, control, and schedules across all its windows.
- **History → Note for selected app / Save routine:** Save per-app notes or exact named-button routines (encrypted per-user).
- **Settings → Watch progress & Review diagnostics:** Monitor accessible progress bars locally for up to 30 minutes, or inspect sanitized stage/turn diagnostics.

> [!IMPORTANT]
> **Upgrading from Preview 11?** Older schedules stay paused because they only saved a window title. Remove each old schedule, pick the target window, and re-add it.

---

## ⚙️ How it works

```mermaid
flowchart LR
  A["🎙️ Voice or text"] --> B["🪟 Selected window"]
  B -->|Named button| D
  B -->|Vision model| C["🧠 AI model"]
  C --> D{"Next step"}
  D -->|Answer or preview| E["👁️ Show result"]
  D -->|Live action| F{"Approve once?"}
  F -->|No| G["🛑 Stop"]
  F -->|Yes| H["🔍 Recheck window"]
  H -->|Changed| G
  H -->|Unchanged| I["🖱️ Act once"]
  I --> B
```

Simple requests like *“Click the Seven button”* can match locally via Windows accessibility. Everything else sends only the selected window to your chosen model, waits for your approval, rechecks that the window hasn't shifted, and runs one step at a time (default 8-turn limit, configurable in Settings).

---

## 🔒 Safety & boundaries

- **Single-window scope** — Capture covers only the window you select (camera is opt-in). Still avoid selecting windows with passwords, terminals, or sensitive data.
- **Human in the loop** — Interactive actions require individual approval; cloud audio and frame uploads prompt before sending. **Stop** cancels pending work (it cannot undo input already sent).
- **Supported controls** — **Background** supports buttons, checkboxes, tabs, lists, expand/collapse, scrolling, and text replacement. **Drive** adds right-click, double-click, hover, straight drags, Unicode typing, and shortcuts (`Ctrl+A`, `Shift+Tab`, arrows).
- **Preview status** — Continuous realtime audio/video and the full upstream macOS feature set are not yet ported. See [WINDOWS-PARITY.md](WINDOWS-PARITY.md).

---

## ⌨️ CLI & MCP

<details>
<summary>Run from PowerShell or connect an MCP client (e.g. Codex CLI)</summary>

### Command line

From the extracted folder in PowerShell:

```powershell
& '.\runtime\python.exe' -I -B -m freefall.cli doctor
& '.\runtime\python.exe' -I -B -m freefall.cli run --text 'Which option is selected?'
```

Add `--live` to allow selecting **Background** or **Drive** in the review window.

### Connect an MCP client

Register the bundled Python runtime with `-I -B -m freefall.windows mcp`:

```powershell
$runtime = Join-Path $env:LOCALAPPDATA 'Programs\Parachuting\runtime\python.exe'
codex mcp add parachuting -- $runtime -I -B -m freefall.windows mcp
```

This exposes `parachuting_run_task`, which opens Parachuting with the request pre-filled so a human picks the window and approves each action.

</details>

---

## 🛠️ Build from source

<details>
<summary>Requirements and build commands (Windows x64, Python 3.13, .NET 4.8)</summary>

Requires Windows x64, Python 3.13, .NET Framework 4.8, and the Windows 10 or 11 SDK for camera support.

```powershell
py -3.13 -m venv .venv
& '.\.venv\Scripts\python.exe' -m pip install -e '.[dev,voice]'
& '.\.venv\Scripts\python.exe' -m pytest
& '.\windows\build.ps1'
```

Builds are written to a timestamped folder under `dist\`. To run the native UI checks against an extracted build:

```powershell
powershell -STA -File .\tests\windows-desktop.ps1 -App .\dist\<timestamp>\Parachuting
```

</details>

---

## 🙏 Credits

Built on [Freefall](https://github.com/walidboulanouar/freefall) ([dc2e9f4](https://github.com/walidboulanouar/freefall/commit/dc2e9f454c8125ddbcc7c9828c68d53159d7dcc0), including [PR 41](https://github.com/walidboulanouar/freefall/pull/41)) under the [MIT License](LICENSE). The offline catalog and ONNX loader adapt the [Freefall local speech module](https://github.com/walidboulanouar/freefall/blob/e369e3e/src/freefall/audio/local_speech.py) for Windows. Parachuting adds the native Windows shell, Credential Manager key storage, local speech, selected-window planner, and installer.
