# Lilier Audio 0.1.0

Windows x64 portable edition · Local recording, conversion and editing · 利莉尔文化传媒

## Switch to English

1. Click the gear in the upper right or press **Ctrl+,** (Control and comma).
2. Under **语言 / Language**, choose **English**. The settings dialog previews the language immediately.
3. Click **Save** to apply the language to all tabs and future launches. **Cancel** leaves the app as it was. To switch back, choose **简体中文** and click **保存设置**.

Finish any recording, timer, conversion, recovery or export before opening Settings. Windows controls, device names, file paths and original error details may use another language. The original studio credit stays visible in both languages.

## Run the portable app

1. **Verify the download.** `LilierAudio.exe` is unsigned, so Windows SmartScreen may show a warning. In the download folder, run `Get-FileHash .\LilierAudio-v0.1.0-win-x64-portable.zip -Algorithm SHA256` in PowerShell. Compare the result with a trusted copy of `SHA256SUMS.txt`. If you cannot verify the source or the hash differs, do not run the app. Leave security protections enabled.
2. **Extract the entire ZIP** to a writable folder. Keep all subfolders, DLLs, notices and licenses together with the executable.
3. **Before running the app, read and agree to the applicable Microsoft license terms listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).** The accompanying license files are in `licenses/`. If you do not agree to these terms, do not use the app.
4. Double-click the extracted `LilierAudio.exe` as a standard user. The portable edition includes .NET and Windows Desktop 10.0.16. You do not need a separate runtime, driver or codec pack.

## Record

Choose **System audio** to capture a playback device, or **Microphone** for one input. Check the device, **Save to** folder and output bit depth. Click **Record**, then **Stop** to save a WAV. Recordings use the device sample rate. Silence counts toward the duration, pauses do not. Grant desktop microphone access in Windows if needed.

- **Start delay** and **Duration** schedule a recording. Keep the app open and the PC awake.
- **Replay buffer** keeps the latest 15, 30, 60 or 300 seconds in memory. Press **Ctrl+S** to save a copy before stopping. Stopping clears unsaved audio. Timers are unavailable in this mode.
- After an interruption, select the original folder and click **Recover recordings**. The app checks unfinished `.wav.lilier-part` files. Some audio at the end may be lost. Long recordings are split near 3.8 GB.

## Convert

Drop files onto **Convert**. Choose the output format, rate, channels, quality and folder. Click **Start conversion**. An existing file with the same name is kept and the new file is numbered. Click a row to see the result. To re-encode a matching file, clear **Copy if settings match** or select an explicit bitrate. For **Join files in queue order**, choose a common sample rate and channel count if the sources differ.

| Format | Input and output |
| --- | --- |
| WAV | Reads 8/16/24/32-bit PCM and 32-bit float. Writes 16/24-bit PCM or 32-bit float. |
| OGG · Vorbis | Reads one logical stream with 1–8 channels. Writes mono or stereo at 8, 16, 22.05, 32, 44.1 or 48 kHz. Original rate also supports 11.025, 12 and 24 kHz. Bitrate is a variable-rate target. Keep LilierAudio.Ogg.dll. |
| MP3 | Reads and writes where available. Output at 32, 44.1 or 48 kHz. |
| M4A / AAC | Reads and writes where available. Output uses AAC-LC at 44.1 or 48 kHz in M4A or ADTS. |
| FLAC | Reads and writes where available. The encoder receives 16-bit PCM. |
| MP4 | Extracts the first audio track where supported. |
| Ogg Opus | Input depends on Windows and failed local container verification. No export. |

System codecs vary. Use WAV for very short clips, precise loops or higher bit depth. Lossy encoders can add delay or padding, and converting may discard tags and cover art.

## Edit

Open audio on **Edit**. Drag across the waveform or enter start and end times. **Detect and preview selection** adjusts the selection using a silence threshold and padding. Listen before exporting. Gain, peak normalization and fades apply to the selection. **Loop seam** plays the end followed by the beginning. **Export selection as WAV** writes a new file. **Split at selection start** saves two parts without applying effects. Editing compressed audio uses a temporary float WAV, so allow enough disk space.

## Shortcuts and privacy

**Ctrl+1 / 2 / 3** switches tabs. **Ctrl+O** opens files. **Ctrl+R** starts recording, **Ctrl+P** pauses or resumes, and **Ctrl+S** stops and saves a regular recording or saves a replay. Global shortcuts are optional.

Processing runs locally. No telemetry or audio uploads. Settings, optional recent file paths and short error logs are stored under `%LOCALAPPDATA%\LilierAudio`. Clicking the repository link in **Settings & About** opens GitHub in your browser.

## Scope and rights

Tested on Windows 10 x64 build 19045. Clean Windows and Windows 11 verification is pending. Windows N editions may lack media features. This version records one device at a time. Per-app capture, mixing, multitrack recording and LUFS are unavailable. Only process audio you are authorized to use.

You may modify the source code authored for Lilier Audio. Do not change, remove, skip, hide or replace the startup screen. Keep the original credit, logo and rights notice for 利莉尔文化传媒 in About. Brand assets may only be displayed unchanged inside Lilier Audio. Redistribution and commercial brand rights are separate. See the [original terms](ASSET_LICENSE.md), [third-party notices](THIRD_PARTY_NOTICES.md) and `licenses/`.

## Feedback

Use [GitHub Issues](https://github.com/Lilier-Studio/LilierAudio/issues) for general questions, bug reports and feature requests. For bugs, include the app version, Windows build, steps to reproduce and any error code. Omit private audio and personal file paths.

**Report security concerns privately.** Follow the [project security policy](https://github.com/Lilier-Studio/LilierAudio/security/policy). Do not post vulnerability details in a public issue or any other public channel.

[简体中文说明](README_ZH.md)
