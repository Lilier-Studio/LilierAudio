# Lilier Audio v0.1.0 开工审查

2026-12-27 · 利莉尔文化传媒 · Windows x64 · 第一阶段决策

**通过本地开发、验证与内部便携构建。外部分发未批准。** 初始化时本地 Git 为空，未连接远端。自研代码建议 MIT，等待负责人决定，暂不附项目 LICENSE。美术与名称另行管理。本审查以单机、本地、非商店分发候选为边界，不代为接受对外分发责任。

## 选型和清单

- C# + [.NET SDK 10.0.405](https://github.com/dotnet/sdk/tree/v10.0.405)，只构建和测试，SDK 本身不入包。用内置 MSBuild、编译器、NuGet，锁 global.json 和恢复图。官方 [10.0 发行元数据](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json) 中 win-x64 ZIP 的 SHA512 为 `0f6f74b00a3a610520f722ae54ef00fdd5039df797eae23f42ed705a0d7d156759ca4aedbf888f5039d60d75e9a547e330e03e3f73a567a06c519fb09237c282`。使用前验证。构建脚本只用已有 PowerShell、Git 和框架类。测试采用自研控制台，无测试框架包。
- 桌面应用直接引用 Microsoft.WindowsDesktop.App.WPF，依赖 Microsoft.NETCore.App。自包含引入微软官方 Microsoft.WindowsDesktop.App.Runtime.win-x64、Microsoft.NETCore.App.Runtime.win-x64、Microsoft.NETCore.App.Host.win-x64 的应用宿主，均为 **10.0.16**，附带内部组件按上游第三方清单。宿主、GC、基础类、XAML、渲染、本地化均是无需安装运行时的组成部分。保留 SDK 发布目录，不裁剪。源码见 [runtime](https://github.com/dotnet/runtime/tree/v10.0.16)、[WPF](https://github.com/dotnet/wpf/tree/v10.0.16)、[Windows Forms](https://github.com/dotnet/winforms/tree/v10.0.16) 和 [桌面打包](https://github.com/dotnet/windowsdesktop/tree/v10.0.16)。参考 [SDK 许可](https://github.com/dotnet/sdk/blob/v10.0.405/LICENSE.TXT)、[runtime 许可](https://github.com/dotnet/runtime/blob/v10.0.16/LICENSE.TXT)、[WPF 许可](https://github.com/dotnet/wpf/blob/v10.0.16/LICENSE.TXT) 与下方 Windows 例外。
- 系统组件只按 [Windows 许可](https://www.microsoft.com/useterms) 调用，随 OS 维护，不能固定补丁或从 System32 复制，当前测试主机 10.0.19045 x64。Microsoft Corporation 版权所有，系统实现未作为开源代码引入。[WASAPI](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording) / MMDevice / COM 获取共享端点及输入，Win32 消息、音频播放、文件和窗口接口支持交互；[MF 读取](https://learn.microsoft.com/windows/win32/medfound/source-reader)、[写入](https://learn.microsoft.com/windows/win32/medfound/sink-writer)、[MP3](https://learn.microsoft.com/windows/win32/medfound/mp3-audio-encoder)、[AAC](https://learn.microsoft.com/windows/win32/medfound/aac-encoder) 由系统提供。无系统 DLL 入包，不承诺独占或受保护内容，不自动安装缺失组件。[支持矩阵](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md#windows) 随维护期变化，能运行与仍在支持期分开报告。
- 外部直接、传递运行库和测试包各 **0**。只手写有限 COM 接口、PCM 文件封装及基础 DSP。代价是 HRESULT、COM 生命周期、结构布局和设备差异须实机回归。替代候选 [NAudio 2.2.1](https://github.com/naudio/NAudio/tree/v2.2.1)，[MIT，© 2020 Mark Heath](https://github.com/naudio/NAudio/blob/v2.2.1/license.txt)，引入时需保留版权及许可。其[聚合包](https://www.nuget.org/packages/NAudio/2.2.1#dependencies-body-tab)会引入多个模块，包括 Asio、Midi、Wasapi、WinMM、Core 等。本次不需要这些模块，未恢复、未审核其完整传递树，不批准入包。FFmpeg、独立编解码器、驱动和 UI 框架亦未选用。若更改须重审并获得批准。

## Windows 二进制例外和再分发门禁

1. [微软说明](https://github.com/dotnet/core/blob/main/license-information-windows.md)把一般文件列为 MIT（© .NET Foundation and Contributors 等），保留许可、版权和所有 THIRD-PARTY-NOTICES，包含随框架复合分发的权利人。源码许可不能代替二进制条款。
2. coreclr.dll、Microsoft.DiaSymReader.Native.*、PresentationNative_cor3.dll、vcruntime140_cor3.dll、wpfgfx_cor3.dll 如随包，适用 [Microsoft .NET Library](https://dotnet.microsoft.com/en-us/dotnet_library_license.htm)。D3DCompiler_47_cor3.dll 适用 [Windows SDK](https://learn.microsoft.com/legal/windows-sdk/license) 可分发代码条款。版权归 Microsoft 及相应供应商。只随提供实质功能的 Windows 应用使用原始目标码，保留全部声明和应用版权，不单独转售组件，不暗示背书，不使其受排斥许可约束。保留原文，外发前由负责人确认分发商与外部终端用户接受至少同等保护条款、赔偿责任、出口及数据告知等要求。应用不接入遥测，系统崩溃报告由系统策略控制。
3. 编解码器可调用性、内容权利、软件再分发与地区性专利是独立问题。未取得独立 AAC 等专利授权，不宣传免专利或绕过保护。商业或跨地区分发前复核用途与权利。
4. 实现后逐文件比对来源及 SHA256，未知文件、缺失声明、漏洞审计失败阻断正式分发。CI 工具只在构建环境运行，需固定提交并补登记。任何公开仓库、推送或正式 Release 另需明确授权。
