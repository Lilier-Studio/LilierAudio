# Lilier Audio 0.1.0 第三方声明

Copyright © 2026 利莉尔文化传媒。此为内部验证版。自研代码的开源许可及公开发行尚待负责人确认，品牌和美术范围见 [ASSET_LICENSE.md](ASSET_LICENSE.md)。下列许可仅覆盖对应的上游组件。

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

以上微软可分发代码仅随提供实质功能的 Windows 应用提供。请保留全部声明。公开分发前，负责人需核对分发者和外部用户接受同等保护条款的安排、版权展示、赔偿义务、出口及隐私要求。软件未获得微软背书。应用无自设遥测。Windows 错误报告等系统功能受系统策略和 [Microsoft 隐私声明](https://privacy.microsoft.com/privacystatement) 约束。

## 由操作系统提供

通过 Windows API 使用 WASAPI、MMDevice、COM、Media Foundation、系统编解码器、窗口和声音播放服务。以上组件由用户的 Windows 安装和维护，遵循其 [系统许可](https://www.microsoft.com/useterms)。不复制系统目录中的 DLL，不内置独立编解码器或驱动。编码能力和可用格式取决于设备及系统组件。用户应确保有权录制、处理和分发所用内容，使用本程序不授予他人内容的权利或单独的编解码专利许可。
