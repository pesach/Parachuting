![Parachuting, a voice and screen assistant for Windows](assets/banner.png)

<h1 align="center">Parachuting for Windows</h1>
<p align="center"><strong>Talk, it clicks.</strong><br>An open-source alternative to OpenAI Skydive for Windows.<br>Connect OpenAI, Claude or Gemini. Talk to the window you choose.</p>
<p align="center">
  <a href="https://github.com/pesach/parachuting/releases/download/v0.1.0-preview.7/ParachutingSetup.exe"><strong>Download for Windows</strong></a> ·
  <a href="#first-flight">First flight</a> ·
  <a href="#connect-openai-claude-or-gemini">Connect a provider</a> ·
  <a href="#connect-an-mcp-client">MCP</a> ·
  <a href="LICENSE">MIT license</a>
</p>

<img align="right" width="340" src="assets/desktop.png" alt="Native Windows panel with the microphone off, Codex CLI selected and Preview active">

Choose an open window. Press and hold the orange microphone or type a request. Parachuting captures that window. It can match a named button locally or ask your chosen model to propose the next step.

Try asking **“Where do I change the font?”** or **“Which option is selected?”** You can get an answer without giving the model control. If it proposes a click, look for the red ring on the captured window.

### Three ways to fly

**Preview** starts here. See one proposed step or read an answer. No mouse or keyboard input.

**Background** asks the app's Windows accessibility controls to do the work. Your pointer stays put. Unsupported controls stop the task.

**Drive** brings the window forward and uses your real mouse and keyboard. Review each step before it runs.

<br clear="right">

## First flight

<img align="right" width="300" src="assets/first-preview.png" alt="First-run guide with a window picker and a Find buttons in this window button">

**[Download Parachuting for Windows](https://github.com/pesach/parachuting/releases/download/v0.1.0-preview.7/ParachutingSetup.exe)**

1. Open **ParachutingSetup.exe** from Downloads. Choose **Install**, then **Open Parachuting**. If you already have a copy, close it first and choose **Update**.
2. Open **Calculator** from the Windows Start menu. In Parachuting, click **Refresh** and choose **Calculator**.
3. Select **Find buttons in this window**. Pick one of the names that appears. A red ring shows where the click would land. Nothing is clicked or sent online.
4. Choose **Back to setup**. You can [connect OpenAI, Claude or Gemini](#connect-openai-claude-or-gemini), or choose **Go to Parachuting** if you already use Codex CLI.

The tour works without an account. To repeat it anytime, open **⚙ → Setup guide**.

<br clear="right">

**Before installing** · Windows x64 and .NET Framework 4.8 are required. This preview is unsigned. Python is included. For a portable copy, [download the ZIP](https://github.com/pesach/parachuting/releases/download/v0.1.0-preview.7/Parachuting-Windows-x64.zip), extract the entire folder and open **Parachuting.exe**. [Upgrade and uninstall help](windows/PACKAGING.md).

## Connect OpenAI, Claude or Gemini

**Pick one provider.** The three options below work with an API key. You don’t need to install Codex CLI.

| Get an API key | Windows variable name | Choose in Parachuting | Example vision model ID |
| --- | --- | --- | --- |
| [OpenAI Platform](https://platform.openai.com/api-keys) | `OPENAI_API_KEY` | **OpenAI** | [`gpt-4.1-mini`](https://developers.openai.com/api/docs/models/gpt-4.1-mini) |
| [Claude Console](https://platform.claude.com/keys/api-keys) | `ANTHROPIC_API_KEY` | **Anthropic** | [`claude-sonnet-5-5`](https://platform.claude.com/docs/en/about-claude/models/overview) |
| [Google AI Studio](https://aistudio.google.com/apikey) | `GEMINI_API_KEY` | **Gemini** | [`gemini-3.6-flash`](https://ai.google.dev/gemini-api/docs/models/gemini-3.6-flash) |

Use an image-capable model available to your account. The IDs above are examples. API usage may incur charges.

1. **Create a key** using the link in your provider’s row. If Parachuting is already running, exit it from the system tray.
2. **Save the key in Windows.** Open Start, search for **Edit environment variables for your account**, and open it. Under **User variables**, choose **New**. Copy the variable name from the table into **Variable name** and paste your API key into **Variable value**. Select **OK** to close each dialog.
3. **Choose your service.** Open Parachuting and select **Set up OpenAI, Claude or Gemini**. Pick your service and confirm with **Use … in Preview**. Parachuting fills in a model for you. You can change it later in **⚙ → Provider and vision model**, where Claude appears as **Anthropic**.

Keep API keys out of the model field, requests and screenshots. Windows user variables are readable by programs running under your account.

**Already using [Codex CLI](https://developers.openai.com/codex/cli/)?** You can skip the API key steps. Sign in with `codex login` and keep **Codex CLI · default** selected.

### Try your first request

1. Open Calculator, click **↻** in Parachuting and select the Calculator window.
2. Stay in **Preview**, ask **“Which number is on the display?”** and press **Run**. Check the provider named in the sharing prompt before you approve it.
3. Compare the answer with Calculator. This checks the model connection without sending clicks or keystrokes. A request like **“Click the Select button”** can be handled locally, so it may skip the model.

If the app reports a missing key, check the variable name and fully exit and reopen Parachuting. If the provider rejects the request, check that the model ID is available to your API project and supports images.

**Voice** uses the installed Windows speech recognizer and default microphone. Hold the microphone button while speaking and release it to submit. Hands-free submits recognized phrases while idle. Say “stop” or use the Stop button to end listening. Minimize to stop and hide in the tray. Double-click the tray icon to return.

Open **⚙** to switch to dark mode, enable **Ctrl+Space** for push-to-talk or transcribe a WAV recording. [Compare Windows features with Freefall](WINDOWS-PARITY.md).

<p align="center"><img width="340" src="assets/desktop-dark.png" alt="Parachuting in dark mode with Preview selected"></p>

**Optional OpenAI dictation** uses a separate OpenAI API key and may incur charges. Open **⚙ → OpenAI dictation**. Windows selects your default microphone when available. Start recording, then choose **Send audio to OpenAI** within 60 seconds. Stop discards unsent audio. Review the transcript before running it. The main microphone button still uses Windows speech.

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

## Other connection options

**Codex CLI** is the default selection. Check your sign-in with `codex login status`. Parachuting starts an ephemeral, read-only CLI request for each step and skips your personal CLI configuration.

**OpenRouter** uses `OPENROUTER_API_KEY`. Follow the Windows steps above, select **OpenRouter**, and enter the full vision model ID from OpenRouter.

**LM Studio** uses localhost on port 1234 by default. Select **LMStudio**, then **Find loaded models** or enter the model ID. A custom HTTPS server must end in `/v1`. This option sends no provider key and asks before sharing a capture.

**Ollama** is available in the upstream Python engine only. The Windows app has no Ollama option. For a local model in the Windows app, choose **LMStudio**.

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
