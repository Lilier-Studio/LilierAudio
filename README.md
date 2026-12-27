# Lilier Audio

A Windows x64 recorder, converter and audio editor from 利莉尔文化传媒. This local v0.1.0 candidate supports Simplified Chinese and English. Public release has not been authorized.

[English quick start](README_EN.md) · [Language settings](docs/screenshots/settings-en.png) · [Record](docs/screenshots/record-en.png) · [Convert](docs/screenshots/convert-en.png) · [Edit](docs/screenshots/edit-en.png)

[中文安装、使用、快捷键和兼容性](README_ZH.md) · [测试与已知限制](docs/TEST_REPORT.md) · [依赖审查](DEPENDENCY_AUDIT.md) · [构建与文件审计](docs/packaging.md)

![Non-destructive editing of a generated test signal](docs/screenshots/edit-en.png)

## Run

Extract the complete portable ZIP and run `LilierAudio.exe` as a regular user. The build includes .NET and Windows Desktop 10.0.16. No SDK, extra driver or external codec bundle is needed. The EXE is unsigned and may trigger SmartScreen. Verify its origin and the SHA256 before opening.

For English, press **Ctrl+,** or click the gear, choose **English** under **语言 / Language**, and click **Save**. The interface updates immediately and remembers your choice.

## Scope

| Feature | Local status |
| --- | --- |
| WASAPI | System mix or one input endpoint, WAV PCM16/24 or float32, pause, timed recording, recovery, optional memory history |
| Conversion | WAV, MP3, M4A, ADTS AAC, Ogg Vorbis and 16-bit FLAC encode/decode, MP4 audio extraction subject to Windows codecs |
| Editing | Zoom, selection, silence detection, trim, gain protection, peak normalization, fades, loop audition, split and join |
| Limitations | No per-process recording, multitrack mixing, LUFS or Opus export. Ogg Vorbis supports one logical stream. Very short lossy files can fail the system codec check. |
| Platform | Tested on Windows 10 build 19045 x64. Check the [current .NET support matrix](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md#windows). Windows 11 and clean-machine testing remain outstanding. |

## Source modifications and branding

Lilier Audio is free of charge. You may modify the source code authored for Lilier Audio under the [source modification and branding terms](ASSET_LICENSE.md). Do not change, remove, skip, hide or replace the startup screen. Keep the original attribution, logo and rights statement for 利莉尔文化传媒 in About. Brand assets may only be displayed unchanged within Lilier Audio.

Redistribution of the software and commercial licensing of brand assets are separate matters. [Third-party components](THIRD_PARTY_NOTICES.md) retain their own licenses.

## Build and test

Use the exact Windows x64 SDK in global.json, PowerShell 7.4+ on PATH, Git, Visual Studio 2022 C++ Build Tools (MSVC 14.44.x) and Windows SDK 10.0.26100.0. The build compiles the [included Xiph sources](docs/OGG_REVIEW.md) locally. The source tree contains no external PackageReferences. Framework runtime packs are resolved at pinned versions. Use a trusted network for the initial restore and advisory checks.

```powershell
. ./scripts/env.ps1
dotnet restore LilierAudio.slnx --configfile NuGet.Config --locked-mode
dotnet build LilierAudio.slnx -c Release --no-restore
dotnet tests/LilierAudio.Tests/bin/Release/net10.0-windows/LilierAudio.Tests.dll
dotnet tests/CaptureProbe/bin/Release/net10.0-windows/CaptureProbe.dll --synthetic
pwsh -NoProfile -File scripts/package.ps1
```

The packaging script checks advisories, licenses and file origins, runs additional codec tests and writes the ZIP, SBOM, inventory and hashes to dist. See [recording tests](docs/capture.md), [codec tests](docs/media.md), [alternative codecs](docs/media-alternatives.md) and [security reporting](SECURITY.md). For feedback, use the original delivery channel. No remote is required. Do not submit private audio or personal paths.
