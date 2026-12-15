![Parachuting, a voice and screen assistant for Windows](assets/banner.png)

<h1 align="center">Parachuting for Windows</h1>
<p align="center"><strong>Talk, it clicks.</strong><br>An open-source alternative to OpenAI Skydive for Windows.<br>Use your voice and screen with Codex CLI or a supported local or cloud vision model.</p>
<p align="center">
  <a href="https://github.com/pesach/parachuting/releases/tag/v0.1.0-preview.6">Windows preview</a> ·
  <a href="#first-flight">First flight</a> ·
  <a href="#choose-your-model">Models</a> ·
  <a href="#connect-an-mcp-client">MCP</a> ·
  <a href="LICENSE">MIT license</a>
</p>

<img align="right" width="340" src="assets/desktop.png" alt="Native Windows panel with the microphone off, Codex CLI selected and Preview active">

Choose an open window. Press and hold the orange microphone or type a request. Parachuting captures that window. It can match a named button locally or ask Codex CLI to propose the next step.

Try asking **“Where do I change the font?”** or **“Which option is selected?”** You can get an answer without giving the model control. If it proposes a click, look for the red ring on the captured window.

### Three ways to fly

**Preview** starts here. See one proposed step or read an answer. No mouse or keyboard input.

**Background** asks the app's Windows accessibility controls to do the work. Your pointer stays put. Unsupported controls stop the task.

**Drive** brings the window forward and uses your real mouse and keyboard. Review each step before it runs.

<br clear="right">

## First flight

1. Get the [per-user installer](https://github.com/pesach/parachuting/releases/download/v0.1.0-preview.6/ParachutingSetup.exe) or [portable ZIP](https://github.com/pesach/parachuting/releases/download/v0.1.0-preview.6/Parachuting-Windows-x64.zip). Extract the whole ZIP before launching **Parachuting.exe**. The preview is unsigned. [Upgrade and uninstall instructions](windows/PACKAGING.md) explain how setup preserves your previous installation.
2. Use Windows x64 with .NET Framework 4.8. The package includes Python. You'll need a vision model separately.
3. Install [Codex CLI](https://developers.openai.com/codex/cli/) and run `codex login`. Check `codex login status` before opening Parachuting. Keep **Codex CLI · default** selected for your first request.
4. Open a window without sensitive content. Click **↻**, select it, stay in **Preview**, and ask **“What controls can you see?”** Press **Run**.
5. Try a live mode when you're ready. **Approve once** applies to one action. **Stop** cancels pending work. Hover over Stop to see the registered global shortcut, normally **Ctrl+Alt+F9**.

**Voice** uses the installed Windows speech recognizer and default microphone. Hold the microphone button while speaking and release it to submit. Hands-free submits recognized phrases while idle. Say “stop” or use the Stop button to end listening. Minimize to stop and hide in the tray. Double-click the tray icon to return.

Open **⚙** to switch to dark mode, enable **Ctrl+Space** for push-to-talk or transcribe a WAV recording. [Compare Windows features with Freefall](WINDOWS-PARITY.md).

<p align="center"><img width="340" src="assets/desktop-dark.png" alt="Parachuting in dark mode with Preview selected"></p>

**Optional OpenAI dictation** uses a separate OpenAI API key and may incur charges. Choose a microphone in settings, start recording, then choose **Send audio to OpenAI** within 60 seconds. Stop discards unsent audio. Review the transcript before running it. The main microphone button still uses Windows speech.

## What happens after you speak?

```mermaid
flowchart LR
  A[Speech or text] --> B[Selected window]
  B -->|Unique named button| D
  B -->|Other requests| C[Vision model]
  C --> D{Next step}
  D -->|Answer or preview| E[Show result]
  D -->|Live action| F{Approve once?}
  F -->|No| G[Stop]
  F -->|Yes| H[Recheck window]
  H -->|Changed| G
  H -->|Unchanged| I[Act once]
  I --> B
```

Each step has a four-minute timeout. Take as long as you need to review sharing and action prompts. The default limit is eight approved actions. Choose 1, 4, 8, 12 or 16 in settings. Press **Ctrl+Enter** in the request box to run. During review, focus **Approve once** and press **Enter** or **Y**. Windows calls already in progress can take longer to return. Check the app itself before relying on a model's answer.

## Choose your model

| Provider | What to enter |
| --- | --- |
| Codex CLI | `default` or a vision model ID available to your signed-in CLI |
| LM Studio | The loaded vision model ID on the local server at port 1234 |
| OpenAI | Vision model ID and `OPENAI_API_KEY` |
| Anthropic | Vision model ID and `ANTHROPIC_API_KEY` |
| Gemini | Vision model ID and `GEMINI_API_KEY` |
| OpenRouter | Vision model ID and `OPENROUTER_API_KEY` |

Codex CLI runs a separate, ephemeral, read-only request with the selected image. It uses your CLI sign-in and skips your personal CLI configuration. The app asks before sharing data with Codex. Only approve a window you are comfortable sending. For a request like **“Click the Select button”**, a unique accessible match can go straight to local review.

For the other cloud providers, set credentials in the environment before launching. Keep keys out of the request and model fields. The app asks before sharing captures, control labels, requests and action history with a cloud provider. LM Studio uses localhost by default. Use **Find loaded models** or enter an ID. A custom HTTPS server must end in `/v1`. This option sends no provider key and asks before sharing a capture. Verify where the server processes your data.

The desktop remembers your provider, model, mode, theme and step limit when you close it. Check the mode before running a new task. Custom server addresses, microphone choices and hotkeys are session-only. Settings and limited diagnostic messages are stored in `%LOCALAPPDATA%\Parachuting`.

## Know the boundaries

- The selected window is the capture boundary. Any visible private information in it can reach the model, including in Preview. Avoid passwords, terminals, account changes and sensitive transactions.
- Background supports compatible buttons, checkboxes, tabs, list selection, expanding and collapsing controls, scrolling on either axis and replacing an entire writable edit field.
- Drive adds right-clicks, double-clicks, pointer movement, straight drags, Unicode typing and selected keyboard shortcuts. These include Ctrl+A, Shift+Tab and Ctrl or Shift with Left, Right, Home or End. There is no automatic switch to Drive.
- A moved, changed, minimized, protected or blank window can stop an action. Animation and blinking carets can trigger the change check. Stop cannot undo input already sent.
- This is an early Windows adaptation. Continuous realtime audio/video, drag gestures, the full upstream MCP toolset and macOS menu-bar UI are outside this preview.

## Windows command line

From the extracted folder, run these commands in PowerShell.

```powershell
& '.\runtime\python.exe' -I -B -m freefall.cli doctor
& '.\runtime\python.exe' -I -B -m freefall.cli run --text 'Which option is selected?'
```

The second command opens a local review locked to Preview. Add `--live` to allow choosing a live mode in the panel. You still choose the target and approve each action.

## Connect an MCP client

Point your client's stdio command at the bundled `runtime\python.exe` with arguments `-I -B -m freefall.windows mcp`. For the standard per-user installation, PowerShell can register it with Codex:

```powershell
$runtime = Join-Path $env:LOCALAPPDATA 'Programs\Parachuting\runtime\python.exe'
codex mcp add parachuting -- $runtime -I -B -m freefall.windows mcp
```

The single tool, `parachuting_run_task`, opens a review window with the request filled in. The person at the computer selects the target, starts the task and approves live actions. The client receives a status, without screenshots or model answers.

## Build from source

Use PowerShell on Windows x64 with Python 3.13 and the .NET Framework 4.8 desktop assemblies. From the repository root:

```powershell
py -3.13 -m venv .venv
& '.\.venv\Scripts\python.exe' -m pip install -e '.[dev,voice]'
& '.\.venv\Scripts\python.exe' -m pytest
& '.\windows\build.ps1'
```

The build checks the embedded Python download against a pinned SHA-256 digest and writes a timestamped directory under `dist`. The Python suite covers the engine and Windows planner. Run [the desktop checks](tests/windows-desktop.ps1) in Windows PowerShell 5.1 with `-App` pointing at the extracted folder. Adding `-CheckCodex` sends the published light panel image to your signed-in CLI for two live requests. Native microphone, desktop input and provider compatibility require separate Windows checks.

## Credits

Built on [Freefall](https://github.com/walidboulanouar/freefall) at [dc2e9f4](https://github.com/walidboulanouar/freefall/commit/dc2e9f454c8125ddbcc7c9828c68d53159d7dcc0), including the [Windows control channel work in PR 41](https://github.com/walidboulanouar/freefall/pull/41). The Python package keeps its upstream import name. Parachuting adds the Windows shell, local speech, a selected-window planner and the installer. This independent project retains the [original MIT notice](LICENSE).
