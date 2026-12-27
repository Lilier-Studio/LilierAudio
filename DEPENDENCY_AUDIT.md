# Lilier Audio v0.1.0 开工审查

2026-12-27 · 利莉尔文化传媒 · Windows x64 · 第一阶段决策

**通过本地开发、验证与内部便携构建。外部分发未批准。** 初始化时本地 Git 为空，未连接远端。本审查以单机、本地、非商店分发候选为边界，不代为接受对外分发责任。

## 源码修改与品牌素材增补决策

负责人允许修改自研源码。启动页必须原样展示，不得修改、删除、跳过、隐藏或替换。关于页面须保留利莉尔文化传媒原有的署名、标识和权益声明。品牌素材仅限在 Lilier Audio 中原样展示。详见[自研源码修改条件与品牌权益声明](ASSET_LICENSE.md)。软件再分发及品牌商业授权另行约定，第三方组件分别适用各自的许可。

负责人提供了启动页头图 `assets/brand/splash.png` 和白色品牌标识 `assets/brand/lilier-white.png`。两张原图作为 WPF 资源内嵌，不增加运行库、字体包或下载步骤。来源及 SHA256 见[品牌资源清单](assets/brand/README.md)。

## OGG 增补决策

负责人已在开工审查之后明确批准为 Ogg Vorbis 转换增加两个上游依赖，libogg 1.3.6 与 libvorbis 1.3.7（含 vorbisenc）。以一个本地 DLL 交付。NuGet 直接和传递包数仍为 0。新增构建工具为开发机已有的 MSVC v143 和 Windows SDK，详见 [逐项授权、安全边界和哈希](docs/OGG_REVIEW.md) 与 [静态运行库说明](docs/packaging.md)。本次批准仅适用于此变更。

## 原始开工选型和清单

- C# + [.NET SDK 10.0.405](https://github.com/dotnet/sdk/tree/v10.0.405)，只构建和测试，SDK 本身不入包。用内置 MSBuild、编译器、NuGet，锁 global.json 和恢复图。官方 [10.0 发行元数据](https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json) 中 win-x64 ZIP 的 SHA512 为 `0f6f74b00a3a610520f722ae54ef00fdd5039df797eae23f42ed705a0d7d156759ca4aedbf888f5039d60d75e9a547e330e03e3f73a567a06c519fb09237c282`。使用前验证。构建脚本只用已有 PowerShell、Git 和框架类。测试采用自研控制台，无测试框架包。
- 桌面应用直接引用 Microsoft.WindowsDesktop.App.WPF，依赖 Microsoft.NETCore.App。自包含引入微软官方 Microsoft.WindowsDesktop.App.Runtime.win-x64、Microsoft.NETCore.App.Runtime.win-x64、Microsoft.NETCore.App.Host.win-x64 的应用宿主，均为 **10.0.16**，附带内部组件按上游第三方清单。宿主、GC、基础类、XAML、渲染、本地化均是无需安装运行时的组成部分。保留 SDK 发布目录，不裁剪。源码见 [runtime](https://github.com/dotnet/runtime/tree/v10.0.16)、[WPF](https://github.com/dotnet/wpf/tree/v10.0.16)、[Windows Forms](https://github.com/dotnet/winforms/tree/v10.0.16) 和 [桌面打包](https://github.com/dotnet/windowsdesktop/tree/v10.0.16)。参考 [SDK 许可](https://github.com/dotnet/sdk/blob/v10.0.405/LICENSE.TXT)、[runtime 许可](https://github.com/dotnet/runtime/blob/v10.0.16/LICENSE.TXT)、[WPF 许可](https://github.com/dotnet/wpf/blob/v10.0.16/LICENSE.TXT) 与下方 Windows 例外。
- 系统组件只按 [Windows 许可](https://www.microsoft.com/useterms) 调用，随 OS 维护，不能固定补丁或从 System32 复制，当前测试主机 10.0.19045 x64。Microsoft Corporation 版权所有，系统实现未作为开源代码引入。[WASAPI](https://learn.microsoft.com/windows/win32/coreaudio/loopback-recording) / MMDevice / COM 获取共享端点及输入，Win32 消息、音频播放、文件和窗口接口支持交互；[MF 读取](https://learn.microsoft.com/windows/win32/medfound/source-reader)、[写入](https://learn.microsoft.com/windows/win32/medfound/sink-writer)、[MP3](https://learn.microsoft.com/windows/win32/medfound/mp3-audio-encoder)、[AAC](https://learn.microsoft.com/windows/win32/medfound/aac-encoder) 由系统提供。无系统 DLL 入包，不承诺独占或受保护内容，不自动安装缺失组件。[支持矩阵](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md#windows) 随维护期变化，能运行与仍在支持期分开报告。
- 开工时外部直接、传递运行库和测试包各 **0**。只手写有限 COM 接口、PCM 文件封装及基础 DSP。代价是 HRESULT、COM 生命周期、结构布局和设备差异须实机回归。替代候选 [NAudio 2.2.1](https://github.com/naudio/NAudio/tree/v2.2.1)，[MIT，© 2020 Mark Heath](https://github.com/naudio/NAudio/blob/v2.2.1/license.txt)，引入时需保留版权及许可。其[聚合包](https://www.nuget.org/packages/NAudio/2.2.1#dependencies-body-tab)会引入多个模块，包括 Asio、Midi、Wasapi、WinMM、Core 等。本次不需要这些模块，未恢复、未审核其完整传递树，不批准入包。FFmpeg、独立编解码器、驱动和 UI 框架亦未选用。若更改须重审并获得批准。

## Windows 二进制例外和再分发门禁

1. [微软说明](https://github.com/dotnet/core/blob/main/license-information-windows.md)把一般文件列为 MIT（© .NET Foundation and Contributors 等），保留许可、版权和所有 THIRD-PARTY-NOTICES，包含随框架复合分发的权利人。源码许可不能代替二进制条款。
2. coreclr.dll、Microsoft.DiaSymReader.Native.*、PresentationNative_cor3.dll、vcruntime140_cor3.dll、wpfgfx_cor3.dll 如随包，适用 [Microsoft .NET Library](https://dotnet.microsoft.com/en-us/dotnet_library_license.htm)。D3DCompiler_47_cor3.dll 适用 [Windows SDK](https://learn.microsoft.com/legal/windows-sdk/license) 可分发代码条款。版权归 Microsoft 及相应供应商。只随提供实质功能的 Windows 应用使用原始目标码，保留全部声明和应用版权，不单独转售组件，不暗示背书，不使其受排斥许可约束。保留原文，外发前由负责人确认分发商与外部终端用户接受至少同等保护条款、赔偿责任、出口及数据告知等要求。应用不接入遥测，系统崩溃报告由系统策略控制。
3. 编解码器可调用性、内容权利、软件再分发与地区性专利是独立问题。未取得独立 AAC 等专利授权，不宣传免专利或绕过保护。商业或跨地区分发前复核用途与权利。
4. 实现后逐文件比对来源及 SHA256，未知文件、缺失声明、漏洞审计失败阻断正式分发。CI 工具只在构建环境运行，需固定提交并补登记。任何公开仓库、推送或正式 Release 另需明确授权。

## 构建后核查补记

- 下载核对通过。官方 SDK ZIP 与开工 SHA512 一致，dotnet.exe 的 Authenticode 为 Microsoft Corporation，状态 Valid。内置 NuGet 为 7.9.1-rc.57119，完整版本及提交后缀由 scripts/package.ps1 检查。三个 nupkg 的作者及 NuGet 仓库签名均已验证，脚本另锁定原始 SHA512。实际版本源与分发原文见 [第三方声明](THIRD_PARTY_NOTICES.md)。
- SDK 恢复图还请求 [Microsoft.AspNetCore.App.Runtime.win-x64 10.0.16](https://www.nuget.org/packages/Microsoft.AspNetCore.App.Runtime.win-x64/10.0.16)，[源码与 MIT](https://github.com/dotnet/aspnetcore/blob/v10.0.16/LICENSE.txt) 归 .NET Foundation and Contributors 等权利人。仅 SDK 恢复使用，未引用 Web 框架，未进入最终 ZIP 或应用依赖图。两个实际发布运行时包和宿主版本未变。无独立 NuGet 包。
- 听音调用系统 [WinMM waveOut](https://learn.microsoft.com/windows/win32/api/mmeapi/nf-mmeapi-waveoutopen)，不复制 WinMM。应用使用 user32 注册快捷键。进程内录的 [Build 前提](https://learn.microsoft.com/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) 未满足；较新系统只查接口导出，不据此宣称通过隔离测试。
- CI 使用 GitHub 官方 [actions/checkout](https://github.com/actions/checkout/tree/3d3c42e5aac5ba805825da76410c181273ba90b1) 固定提交 3d3c42e5aac5ba805825da76410c181273ba90b1，GitHub 及贡献者，[MIT](https://github.com/actions/checkout/blob/3d3c42e5aac5ba805825da76410c181273ba90b1/LICENSE)。由 GitHub 托管 runner 执行，仅检出源码和完整历史，未复制或分发 Action 代码、其运行环境或工具依赖。详细边界见 [打包与审计](docs/packaging.md)。
- Windows 应用标记由本项目绘制。打包时分别核对矢量字典、应用图标及负责人提供的两份 PNG 的 SHA256。原始开发任务书仅留在工作目录，不纳入源码或分发。
