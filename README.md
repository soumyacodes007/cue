<p align="center"><img src="src/Cue.App/Assets/cue-256.png" width="96" alt="Cue"></p>

<h1 align="center">Cue</h1>

<p align="center">A teleprompter for Windows that follows your voice and stays out of your screen share.</p>

Paste your script and press **Ctrl+Alt+P**. A black pill appears at the top of your screen, right under the webcam. As you talk, Cue listens, lights up the next words you need to say, and rolls finished lines up like movie credits. Screen sharing, recordings and screenshots leave it out; you still see it.

- **Follows your voice.** Speech recognition runs on your PC (sherpa-onnx). Filler words, small slips and skipped sentences don't throw it off.
- **Hidden from recordings.** The pill is left out of screen capture and screen sharing but stays on your display.
- **Checklist mode.** No script? List your talking points. Each one ticks off once you've talked about it in your own words.
- **Never in the way.** It never takes focus from the app you are presenting. Drag it anywhere, switch on click-through, or use global shortcuts.
- **Pace and time left** in the pill, worked out from how fast you are actually speaking.
- **Import** `.txt`, `.md` and `.docx` scripts.

## Install

Download `CuePrompter-win-Setup.exe` from [Releases](../../releases/latest) and run it. Cue installs for your user only (no admin needed), adds Start menu and desktop shortcuts, and updates itself from new releases.

On first start Cue downloads its speech model once (57 MB). After that it works offline.

Needs Windows 10 version 2004 or later, or Windows 11, and a microphone.

## Using it

1. Paste your script into the **Script** tab, or click **Import…**.
2. Press **Start** or **Ctrl+Alt+P** from anywhere.
3. Read. The next six words are white and everything else is grey. When you finish a line it rolls up; the faded line at the bottom shows more is coming.

Put stage directions in `[square brackets]`, for example `[show the demo]`. Cue shows them in amber and doesn't wait for you to say them. Numbers work as you'd say them: "2026" matches "twenty twenty six".

| Shortcut | Action |
|---|---|
| Ctrl+Alt+P | Start · pause · resume |
| Ctrl+Alt+R | Restart from the top |
| Ctrl+Alt+← / → | Previous / next sentence (checklist: bring back / tick off a point) |
| Ctrl+Alt+. | Stop and hide |
| Ctrl+Alt+H | Hide · show in recordings |
| Ctrl+Alt+T | Click-through on · off |

You can change any of them in **Settings → Shortcuts**.

Click the pill to pause or resume. Scroll over it to nudge forward or back a word at a time. Right-click it for more options. Drag it to move it; drop it near the top centre and it snaps back. Settings also covers text size, width, number of lines, how many words light up, which display it uses, the microphone and the speech model.

Closing the main window keeps Cue in the notification area, so the shortcuts keep working. Quit it from the tray icon.

### Checklist mode

Put one talking point per line in the **Checklist** tab. Bullets, numbers and `[ ]` boxes are fine. The pill shows the current point in white and the next ones in grey. Talk about the point in your own words; once Cue hears you cover it, it ticks off and rolls away.

- **Offline, by default:** a point counts as covered once you've said its key words. "Hide it from screen recordings" ticks off when you say something like "I'm hiding it so the recording can't see it".
- **With the optional checklist AI**, Cue also catches paraphrases that share no key words. Turn it on in **Settings → Checklist AI** and pick Google Gemini, OpenRouter, OpenAI, or a local model through Ollama or LM Studio. Only what you said about the current point is sent, and only to the service you choose. The key is encrypted for your Windows account.
- Ctrl+Alt+→ ticks a point off by hand, and Ctrl+Alt+← brings the last one back.

## Hiding from recordings

With **Hide from screen recordings** on (the default), the pill uses `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`. Windows leaves it out of screenshots, screen recordings and screen sharing, and still draws it on your display: the capture shows what is underneath, not a black box. The light in the pill's corner shows the state. A hollow ring means hidden; a red dot means visible in recordings.

Windows applies this to its own screen-capture APIs, which screen sharing and recording apps such as Zoom, Teams, browsers, OBS, the Snipping Tool and Game Bar build on. It is a display setting, not a security feature: a camera pointed at your screen still sees it, and a tool that captures some other way could too. Test once with the app you actually use.

## Privacy

- Speech is recognised on your PC. Audio never leaves it.
- No accounts, no analytics, no telemetry.
- Settings, scripts and the speech model live in `%LOCALAPPDATA%\Cue`. Errors are logged to `cue.log` there.
- The only network traffic is:
  - the one-time model download from the sherpa-onnx GitHub releases (checked against a SHA-256 hash)
  - update checks against this repository's releases
  - the checklist AI, if you turn it on

## How it follows you

The recogniser streams a running transcript of what you're saying and revises it as it hears more. Each update is lined up against the next few words of the script:

- A heard word moves the position to the nearest upcoming word that matches it. The match is forgiving: "recognitoin" still matches "recognition", and "recording" matches "record".
- Common words like "the" can only confirm the very next word; they can never jump ahead.
- Jumping more than two words needs a distinctive word.
- Three words in a row that match the script re-sync up to 40 words ahead, for when you skip a sentence.
- Every update is re-read from the start of what you're saying, so revisions never strand the position, and the position never moves back on its own.

Pausing between sentences ends an utterance, so long talks stay quick to follow.

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build Cue.slnx
dotnet test Cue.slnx
dotnet run --project src/Cue.App
```

`Cue.exe --audio reading.wav` plays a 16 kHz mono WAV file in place of the microphone. It's handy for trying Cue without speaking and for recording demos. To check recognition against real models, point the speech tests at a folder of unpacked models and a recording:

```powershell
$env:CUE_MODELS = "C:\path\to\models"; $env:CUE_AUDIO = "C:\path\to\audio"   # script.wav + script.txt
dotnet test tests/Cue.Speech.Tests --logger "console;verbosity=detailed"
```

| Project | What it does |
|---|---|
| `Cue.Core` | Script parsing, voice following, checklist matching, pace, import and settings. Plain .NET, fully tested. |
| `Cue.Speech` | Streaming recognition with sherpa-onnx; model download, verification and unpacking. |
| `Cue.Judge` | The optional checklist AI: any OpenAI-compatible chat API, asked only when you pause. |
| `Cue.Windows` | Win32: capture hiding, overlay window styles, global hotkeys, microphone, monitors, encrypted secrets. |
| `Cue.App` | The WPF app: the prompter pill, main window, tray icon and the controller tying it together. |

### Releases

Push a tag like `v0.2.0`. The release workflow then:

1. runs the tests
2. publishes a self-contained build
3. packs it with [Velopack](https://velopack.io)
4. publishes the installer and update packages as a GitHub release

Installed copies update from there. Updates need the repository's releases to be public.

## Speech models

| Model | Size | Notes |
|---|---|---|
| English · fast (Kroko zipformer) | 57 MB | Default. About 20× faster than real time on a laptop CPU. |
| English · accurate (NeMo FastConformer) | 103 MB | Bigger, slower; an option for hard audio. |

Both followed an 84-word test reading word for word.
