# Lilier Audio 0.1.0 第三方声明

Copyright © 2026 利莉尔文化传媒。允许按[自研源码修改条件与品牌权益声明](ASSET_LICENSE.md)修改本项目的自研源码。该声明规定了启动页和关于页面须保留的内容。下列第三方组件独立适用各自的许可。

**使用前请阅读。** 最终用户及另获授权的分发商均须阅读并同意随附的 [Microsoft .NET Library 条款](licenses/Microsoft-NET-Library.html)及 [Windows SDK 条款](licenses/Microsoft-Windows-SDK.html)中适用于相应组件的规定。如不同意，请勿使用或分发本软件。本声明不单独授予再分发权。

**Before use.** End users and separately authorized distributors must read and agree to the applicable provisions of the included [Microsoft .NET Library terms](licenses/Microsoft-NET-Library.html) and [Windows SDK terms](licenses/Microsoft-Windows-SDK.html). If you disagree, do not use or distribute this software. This notice does not grant redistribution rights.

## 随应用提供的微软组件

Windows x64 应用包含 .NET 10.0.16 的基础运行时、WPF 桌面运行时及生成应用 EXE 所用的宿主。Microsoft Corporation、.NET Foundation and Contributors 及所列权利人保留各自权利。没有额外引用独立的第三方 NuGet 库。框架自身包含上游代码，相应声明完整保留在 `licenses/` 中。

| 来源 | 随附原文 |
| --- | --- |
| [Microsoft.NETCore.App.Runtime.win-x64 10.0.16](https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.win-x64/10.0.16) | [许可](licenses/runtime-LICENSE.TXT) 和 [第三方声明](licenses/runtime-THIRD-PARTY-NOTICES.TXT) |
| [Microsoft.WindowsDesktop.App.Runtime.win-x64 10.0.16](https://www.nuget.org/packages/Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.16) | [许可](licenses/windowsdesktop-LICENSE.TXT) |
| [WPF 10.0.16](https://github.com/dotnet/wpf/tree/v10.0.16) | [许可](licenses/wpf-LICENSE.TXT) 和 [第三方声明](licenses/wpf-THIRD-PARTY-NOTICES.TXT) |
| [Windows Forms 10.0.16](https://github.com/dotnet/winforms/tree/v10.0.16) 的桌面共享组件 | [许可](licenses/winforms-LICENSE.TXT) 和 [第三方声明](licenses/winforms-THIRD-PARTY-NOTICES.TXT) |
| [微软提供的 .NET Windows x64 发行版](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)，SDK 10.0.405 中的 Microsoft.NETCore.App.Host.win-x64 10.0.16 宿主模板 | [随发行版提供的条款](licenses/dotnet-win-x64-LICENSE.txt) 和 [综合声明](licenses/dotnet-win-x64-ThirdPartyNotices.txt) |

两个运行时包的元数据均指向 [dotnet/dotnet 提交 70751fc](https://github.com/dotnet/dotnet/tree/70751fcf866e05a69b085a8d9e233b5da81aef80)。框架的综合声明也可能涵盖其他平台、工具或配置中使用的代码。本包实际携带的文件以外附的 FILES.csv 为准。

## Windows 二进制条款

依据 [微软的逐文件许可说明](https://github.com/dotnet/core/blob/main/license-information-windows.md)，多数 .NET 文件适用 MIT，以下 Windows 文件另有条款。

- `coreclr.dll`、`PresentationNative_cor3.dll`、`vcruntime140_cor3.dll`、`wpfgfx_cor3.dll` 适用 [Microsoft .NET Library 条款](licenses/Microsoft-NET-Library.html)（[微软网页](https://dotnet.microsoft.com/en-us/dotnet_library_license.htm)）。
- `D3DCompiler_47_cor3.dll` 适用 [Windows SDK 条款](licenses/Microsoft-Windows-SDK.html)（[微软网页](https://learn.microsoft.com/en-us/legal/windows-sdk/license)、[再分发清单](https://learn.microsoft.com/en-us/legal/windows-sdk/redist)）。

以上微软可分发代码仅随本 Windows 应用提供。请保留全部声明。分发商须履行适用的分发义务，包括要求下游分发商和最终用户同意至少提供同等保护的条款。软件未获得微软背书。应用无自设遥测。Windows 错误报告等系统功能受系统策略和 [Microsoft 隐私声明](https://privacy.microsoft.com/privacystatement) 约束。

## Ogg Vorbis

本地模块 `LilierAudio.Ogg.dll` 静态链接以下两个 Xiph 上游组件的选定源码。用户端无需额外安装。两份 BSD-3-Clause 原文随包保留，包含许可条件和免责声明。请勿暗示上游为本应用背书。

- [libogg 1.3.6](https://github.com/xiph/ogg/tree/v1.3.6)，Copyright (c) 2002, Xiph.org Foundation。[COPYING](licenses/libogg-1.3.6-COPYING.txt)
- [libvorbis 1.3.7](https://github.com/xiph/vorbis/tree/v1.3.7)，Copyright (c) 2002-2020 Xiph.org Foundation。包括 vorbisenc，排除 vorbisfile。[COPYING](licenses/libvorbis-1.3.7-COPYING.txt)

该模块使用微软 MSVC v143 的发行版静态 C 运行库和 Windows SDK UCRT。对外分发需另行核对 [Visual Studio 条款](https://visualstudio.microsoft.com/license-terms/)、[再分发清单](https://learn.microsoft.com/visualstudio/releases/2022/redistribution) 和 [Windows SDK 条款](licenses/Microsoft-Windows-SDK.html)。静态组件更新需要重新构建。

## 由操作系统提供

通过 Windows API 使用 WASAPI、MMDevice、COM、Media Foundation、系统编解码器、窗口和声音播放服务。以上组件由用户的 Windows 安装和维护，遵循其 [系统许可](https://www.microsoft.com/useterms)。不复制系统目录中的 DLL，不捆绑驱动。MP3、AAC、M4A 和 FLAC 的可用性取决于系统组件。用户应确保有权录制、处理和分发所用内容，使用本程序不授予他人内容的权利或单独的编解码专利许可。
