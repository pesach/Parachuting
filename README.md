![Parachuting, a voice and screen assistant for Windows](assets/banner.png)

<h1 align="center">Parachuting for Windows</h1>
<p align="center">
  <strong>Talk, it clicks.</strong><br>
  A free, open-source Windows alternative to OpenAI Skydive.<br>
  Use OpenAI, Claude, Gemini, OpenRouter, Codex CLI, or local open-source servers (LM Studio, vLLM, llama.cpp, Ollama) with any window you choose.
</p>
<p align="center">
  <a href="https://github.com/pesach/Parachuting/releases/tag/v0.1.0-preview.12">Download</a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="#connect-a-model">Connect a model</a> ·
  <a href="#choose-your-voice-engine">Voice options</a> ·
  <a href="#guided-preview-and-privacy">Guided Preview</a> ·
  <a href="#connect-an-mcp-client">MCP</a> ·
  <a href="LICENSE">MIT license</a>
</p>

<img align="right" width="340" src="assets/desktop.png" alt="Parachuting native Windows panel">

Pick an open window, hold the orange microphone (or type a request), and Parachuting looks at that window to answer questions or propose the next click.

Start by asking **“Where do I change the font?”** or **“Which option is selected?”** — no clicks needed. When it proposes an action, you'll see a red ring on the target before anything happens.

### Three modes

- **Preview** *(default)* — Shows the proposed action or answer without touching your mouse or keyboard.
- **Background** — Uses Windows accessibility controls behind the scenes so your cursor stays free. Stops if a control isn't supported.
- **Drive** — Brings the window forward and uses your real mouse and keyboard, asking you to approve each step.

<br clear="right">

## Quick start

1. **Install** — Download the [per-user installer](https://github.com/pesach/Parachuting/releases/download/v0.1.0-preview.12/ParachutingSetup.exe) or [portable ZIP](https://github.com/pesach/Parachuting/releases/download/v0.1.0-preview.12/Parachuting-Windows-x64.zip) *(Windows x64, .NET Framework 4.8; Python is bundled, preview is unsigned)*. See [upgrade & uninstall notes](windows/PACKAGING.md).
2. **Try it right away** — On first launch, the built-in tour lets you inspect buttons in any open window (like Calculator) with no account or API key required.
3. **Connect a model** — Pick one provider below, paste your API key in Parachuting, and try a request in **Preview**.
4. **Go live when ready** — Switch to **Background** or **Drive**, review each step with **Approve once**, and stop anytime with **Stop**, **Esc twice**, or **Ctrl+Alt+F9**.

## Connect a model

Pick any one provider below (API usage may incur charges from your provider):

| Provider | Get an API key | Choose in Parachuting | Example vision model |
| --- | --- | --- | --- |
| **OpenAI** | [OpenAI Platform](https://platform.openai.com/api-keys) | **OpenAI** | [`gpt-4.1-mini`](https://developers.openai.com/api/docs/models/gpt-4.1-mini) |
| **Claude** | [Claude Console](https://platform.claude.com/keys/api-keys) | **Anthropic** | [`claude-sonnet-5-5`](https://platform.claude.com/docs/en/about-claude/models/overview) |
| **Gemini** | [Google AI Studio](https://aistudio.google.com/apikey) | **Gemini** | [`gemini-3.6-flash`](https://ai.google.dev/gemini-api/docs/models/gemini-3.6-flash) |

1. Open **⚙ → Setup guide** (or pick a provider under **⚙ → Provider and vision model**).
2. Click **Open** to create a key on your provider's site, paste it into the masked key field, and click **Save key**.
3. Keys are encrypted per-user in **Windows Credential Manager** and work immediately — no restart needed. *(You can also use `OPENAI_API_KEY`, `ANTHROPIC_API_KEY`, `GEMINI_API_KEY`, or `OPENROUTER_API_KEY` environment variables if you prefer.)*

### Other model options

- **[Codex CLI](https://developers.openai.com/codex/cli/)** *(default)* — Already signed in with `codex login`? Skip the API key and keep **Codex CLI · default** selected.
- **OpenRouter** — Choose **OpenRouter** in Settings, save your key, and enter any vision model ID.
- **Local open-source models** — Choose **LMStudio** (`:1234`), **vLLM** (`:8000`), **Local server** (`:8080`, for `llama.cpp` / Unsloth / any OpenAI-compatible server), or **Ollama** (`:11434`). Click **Find loaded models**, or enter any custom `http://localhost:<port>/v1` or trusted `https://.../v1` endpoint.

### Test your connection

1. Open **Calculator**, click **↻** in Parachuting, and select **Calculator**.
2. In **Preview**, ask **“Which number is on the display?”** and press **Enter**.
3. Confirm the sharing prompt and compare the answer with Calculator.

## Voice, dark mode & shortcuts

<p align="center"><img width="340" src="assets/desktop-dark.png" alt="Parachuting in dark mode"></p>

### Choose your voice engine

**Just want to talk?** Hold the microphone, speak, then release. Windows speech uses your default microphone and needs no API key or extra model download. Turn on **Hands-free** for continuous Windows recognition and say *“stop”* to cancel.

**Preview 11** adds seven more choices under **⚙ → Push-to-talk speech**.

Choose speech and screen models independently. Dictate offline with Parakeet while using Codex CLI, Claude, Gemini or OpenAI for the screen.

| On this PC | One-time download | When to pick it |
| --- | ---: | --- |
| **Windows** · default | None | Start here. Also handles hands-free listening and WAV files. |
| **[Parakeet v3](https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3)** · `parakeet:v3` | 670 MB | Try this first for offline dictation in 25 European languages. |
| **[Canary Flash](https://huggingface.co/nvidia/canary-180m-flash)** · `canary:180m-flash` | 582 MB | English, German, French or Spanish. Uses your Windows language when supported, otherwise English. |
| **[Whisper Small](https://huggingface.co/onnx-community/whisper-small)** · `whisper:small` | 250 MB | The smallest multilingual download. |
| **[Whisper Turbo](https://huggingface.co/onnx-community/whisper-large-v3-turbo)** · `whisper:turbo` | 1.09 GB | A larger multilingual option if you have the disk space. |

1. Choose an offline engine and click **Download or verify**. Parachuting checks the file sizes and SHA-256 hashes. Models run on the CPU and stay in `%LOCALAPPDATA%\Parachuting\models`.
2. Hold the mic and wait for **Recording** before speaking. Release after up to 60 seconds. For another input, select **Choose a different microphone**.
3. Review or edit the transcript, then press **Run**. Offline speech keeps audio on your PC. Running the request can still share text and the chosen window with your screen model.

#### Prefer cloud transcription?

| Service | Speech model | Key |
| --- | --- | --- |
| [OpenAI](https://platform.openai.com/docs/guides/speech-to-text) | `openai:gpt-4o-mini-transcribe` | `OPENAI_API_KEY` |
| [Gemini](https://ai.google.dev/gemini-api/docs/audio) | `gemini:gemini-3.5-flash-lite` | `GEMINI_API_KEY` |
| [DeepSeek](https://api-docs.deepseek.com/guides/asr/) | `deepseek:asr` | `DEEPSEEK_API_KEY` |

Select the service and use **Save speech key** if needed. OpenAI and Gemini share keys with their matching screen providers. Removing a shared key affects both. The desktop app asks before uploading each recording. Decline to discard it. Cloud fees may apply. Changing your screen model never switches the speech service.

For developers, the separate session server accepts these model IDs with `serve --stt`. Install local models in Settings first and configure cloud keys in the server environment. The desktop confirmation dialog applies only to desktop recordings.

### Shortcuts and background tasks

- **Keyboard shortcuts** — **Enter** or **Ctrl+Enter** to run (**Shift+Enter** for a new line), **Enter** / **Y** when **Approve once** is focused, **Ctrl+Space** for push-to-talk (toggle in Settings), and **Ctrl+Alt+F9** (or **Esc** twice) to stop immediately.
- **System tray, queue & notifications** — Minimize **Preview** or **Background** tasks to keep working in the tray with notifications when approval or input is needed (**Drive** stops on minimize for safety). Queue follow-up tasks while busy, view **History** to reuse past requests, set recurring **Preview-only** scheduled checks, and use **⚙ → Check for updates** for SHA-256-verified upgrades.

## Preview 14 in development

The public download above is Preview 12. Build from source for the new controls.

### Live tools and automation

Open **Settings → Live tools and automation**. Everything starts off. Use the panel or tray **Stop** command, press Esc twice, or use the shortcut shown by the Stop button. Closing the app ends these sessions.

| Goal | How to use it |
| --- | --- |
| Watch a window | Select the window and choose **Stream window**. The local preview samples about twice a second and stays active in the tray. Changing targets stops it. |
| Follow changes with a model | Choose **Analyze window changes** and check the destination. After confirmation, the app can send a changed frame up to once every 10 seconds for 15 minutes, even when minimized. This can incur charges and include anything that appears later. Replies are read-only. |
| Use the camera | Choose **Start camera**. Leaving the view closes the camera. For either source, enter a question and choose **Review snapshot** to freeze one frame. Check the image and destination before **Send once**. |
| Get an early button match | Choose Windows speech and enable **Find buttons while I speak**. Say “Click the Refresh button.” The app reads accessible button names and checks partial speech locally. It rechecks the target when you finish. Partial words never trigger clicks or model requests. |
| Approve by voice | Enable **Approve actions by voice** for Background or Drive. Review the exact step and speak the displayed phrase within 20 seconds. Requires Windows English speech and the default mic. The phrase works once. Losing focus ends the voice prompt. Hands-free listening switches off. |
| Click when a button appears | In **Background**, choose a supported button, **On appearance**, and a click limit. Choose **Review automation**. A visible match can fire immediately. It must disappear and return to fire again. |
| Run unattended | Choose **Repeat at an interval** and enter seconds between clicks, a **Click limit** and an **Approval duration** in minutes. The defaults are 10 seconds, 1 click and 15 minutes. Enter positive whole numbers. The first click waits one interval, so choose a duration longer than that interval. Review the values before approving. The run ends at whichever limit comes first. Stop and review again to change them. The app must remain running and the desktop unlocked. |

**Voice approval does not identify the speaker.** Anyone or anything audible to the mic that can repeat the displayed phrase could approve a sensitive action. Leave this off in shared spaces. External review requests still require manual approval.

Automatic clicks use Windows accessibility in a single window. Supported labels include Refresh, Reload, Zoom in/out, Next page, Previous page, Play, Pause, Zero and 0. Verify the actual control in a trusted app first. A label cannot guarantee the outcome. Changes to window identity, position or title, ambiguous buttons, and protected forms can stop a run. Stop cannot undo a click already dispatched.

### Preview 13 improvements

- **Take over Drive.** Physical mouse or keyboard activity outside the panel during planning or input interrupts Drive. Choose **Resume** or say “continue” with hands-free listening already on. Parachuting checks a fresh view and asks again before sharing with a cloud model or acting. Interrupted proposals count toward the turn limit. At the limit, Drive stops and clears the queue. If input may have been partially sent, check the target and start a new request. **Stop** clears queued work.
- **Give slow apps time.** Saved routines briefly wait for a missing button. Ambiguous matches stop the routine. For multi-step tasks, Parachuting checks for a visible change and blocks a repeated identical action on an apparently unchanged window. A visual change alone cannot confirm success.
- **Check your microphone.** Watch the local level while speaking. In Settings, change the default input in Windows or choose another microphone for a transcription provider. The provider recorder discards digital silence before transcription and warns about very quiet audio before cloud sharing.
- **Keep details private.** Task notifications omit titles, proposed input and model replies. Windows masks detected password fields before encoding the selected window. Custom controls can hide their purpose from Windows. Review what is visible and use **Never share** for sensitive apps.
- **Avoid competing tasks.** Only one Parachuting task can control input per Windows user session. Read-only Preview remains available. A model stream that ends without the required completion signal cannot authorize an action.

### Optional server configuration

Server requests may use the configured model for each role. To permit additional exact model IDs, set `allowed_providers`, `allowed_deciders` or `allowed_live_providers` in the user configuration or an explicitly selected configuration file. The corresponding `FREEFALL_ALLOWED_PROVIDERS`, `FREEFALL_ALLOWED_DECIDERS` and `FREEFALL_ALLOWED_LIVE_PROVIDERS` variables accept comma-separated specifications. Automatic project-local `freefall.toml` loading accepts tuning settings only. Move trusted routing settings into user configuration. The Windows panel still uses its own provider settings.

## Guided Preview and privacy

New in **Preview 12** — follow a task step by step, ask about a selected area, or block an app from capture and control.

### Learn a task without handing over the mouse

Select a window, choose **Preview → Show me how**, enter your goal and press **Run**. Follow the highlighted instruction in the app yourself. Choose **Repeat** to see it again or **Next** to check a fresh view. **Stop** ends the walkthrough. Turn on **Settings → Speak replies on this PC** for optional Windows narration. Hands-free listening pauses during playback.

### Ask about one detail

Select **Preview → Ask about this area** and type a question. Drag over part of the selected window. Check the cropped image and destination, then choose **Send crop** or cancel. Only the crop and your question go to the model as task content. This mode skips accessibility labels, app notes and previous turns, and cannot dispatch input. Area questions and guided steps require you to be present.

To exclude an app altogether, select its window and open **Settings → Never share**. Blocking an executable name applies across its windows and copies, including scheduled checks and externally requested tasks. This blocks access to that app directly. It cannot hide sensitive information displayed inside a different app.

### Keep scheduled checks on the right window

**Upgrading from Preview 11?** Older schedules stay paused because they only saved a window title. Remove each old schedule, choose the intended window and add it again in Settings.

Scheduled checks run in Preview. They require one eligible window with the saved app path and exact title. A missing, renamed, blocked or ambiguous window stops the check. Checks wait while you are recording, listening hands-free, using the guide or selecting an area. **Run now** follows the same rules. Switching away from Preview clears the area and walkthrough selections.

Windows can run multiple apps under the same process (`ApplicationFrameHost.exe`). A **Never share** block on that host covers all of them. Schedules, notes and routines are unavailable for that shared host.

### Reuse reviewed work

- **History → Note for selected app** saves a preference for the executable path, shared by its windows and browser tabs. Choose **Include note**, **Skip note** or **Cancel** before sharing it with a model. Scheduled checks skip notes. If a saved item cannot be read, you can remove it individually in History.
- **History → Save routine** appears for an exact named button you reviewed. Choose the matching app window and **Review** to locate that button again. A missing or ambiguous match stops the routine. Live input still requires your approval. Routines store the app path and button name. App notes and routines use Windows per-user encryption.
- **Settings → Watch progress** looks for accessible progress bars in the selected window. Pick one and choose **Watch** for up to 30 minutes. Stopping a task leaves the watch running. Use **Stop watching** to end it. A completion alert means the bar reached 100%. If the bar disappears or the watch expires while the panel is hidden, a separate alert explains why monitoring ended. No screenshots or clicks are involved.
- **Settings → Review diagnostics** shows the last task's stage, outcome, turns, answers and sent actions. Review the summary before copying it. It omits titles, prompts, typed text, screenshots, file paths and keys. Nothing is sent automatically.

## How it works

```mermaid
flowchart LR
  A[Voice or text] --> B[Selected window]
  B -->|Named button| D
  B -->|Vision model| C[AI model]
  C --> D{Next step}
  D -->|Answer or preview| E[Show result]
  D -->|Live action| F{Approve once?}
  F -->|No| G[Stop]
  F -->|Yes| H[Recheck window]
  H -->|Changed| G
  H -->|Unchanged| I[Act once]
  I --> B
```

Simple requests like *"Click the Seven button"* can match locally via Windows accessibility. Everything else sends only the selected window to your chosen model, waits for your approval, rechecks that the window hasn't shifted, and runs one step at a time. The default limit is 8 turns, adjustable in Settings. Questions count as turns and are tracked separately from actions.

## Safety & boundaries

- **Single-window scope** — Screen capture covers the window you select. The camera is a separate opt-in source. Still, avoid selecting windows with passwords, terminals, or sensitive data.
- **Human in the loop** — Interactive actions require individual approval. Optional automatic clicks use a bounded session approval. The app asks before sharing captures with cloud providers. Stop cancels pending work (it cannot undo input already sent).
- **What's supported** — **Background** supports buttons, checkboxes, tabs, lists, expand/collapse, scrolling, and replacing text fields. **Drive** adds right-click, double-click, hover, straight drags, Unicode typing, and common navigation shortcuts (`Ctrl+A`, `Shift+Tab`, arrows).
- **Preview status** — Continuous realtime audio/video and the full upstream macOS feature set are not yet ported. See [WINDOWS-PARITY.md](WINDOWS-PARITY.md) for details.

## CLI & MCP

### Command line

From the extracted folder in PowerShell:

```powershell
& '.\runtime\python.exe' -I -B -m freefall.cli doctor
& '.\runtime\python.exe' -I -B -m freefall.cli run --text 'Which option is selected?'
```

Add `--live` to allow selecting **Background** or **Drive** in the review window.

### Connect an MCP client

Register the bundled Python runtime with `-I -B -m freefall.windows mcp`. For example, with Codex CLI:

```powershell
$runtime = Join-Path $env:LOCALAPPDATA 'Programs\Parachuting\runtime\python.exe'
codex mcp add parachuting -- $runtime -I -B -m freefall.windows mcp
```

This exposes one tool, `parachuting_run_task`, which opens Parachuting with the request pre-filled so a human picks the window and approves each action. Only a short status is returned to the client.

## Build from source

Requires Windows x64, Python 3.13, .NET Framework 4.8 and the Windows 10 or 11 SDK for camera support.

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

## Credits

Built on [Freefall](https://github.com/walidboulanouar/freefall) ([dc2e9f4](https://github.com/walidboulanouar/freefall/commit/dc2e9f454c8125ddbcc7c9828c68d53159d7dcc0), including [PR 41](https://github.com/walidboulanouar/freefall/pull/41)) under the [MIT License](LICENSE). The offline catalog and ONNX loader adapt the [Freefall local speech module](https://github.com/walidboulanouar/freefall/blob/e369e3e/src/freefall/audio/local_speech.py) for Windows. Parachuting adds the native Windows shell, Credential Manager key storage, local speech, selected-window planner, and installer.
