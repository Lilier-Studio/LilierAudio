# Lilier Audio v0.1.0 实机测试与交付记录

2026-12-27 至 2026-12-28 · Windows x64 本地验收 · 利莉尔文化传媒

本报告保留 **发布前测试包** 的实测数据、截图、体积和散列，尚未完成跨系统和全部设备验收。开工审查提交为 `4f15adf`，测试包源码为 `fa5c9c9011d03187906572ac61fab839d07a98c8`。负责人已批准 OGG 转换的两项依赖，见 [OGG 授权与实现记录](OGG_REVIEW.md)。

仓库公开后，已在 [Windows 2022 构建机](https://github.com/Lilier-Studio/LilierAudio/actions/runs/52149936744)通过自动测试和打包检查。发行准备阶段更新了仓库提示和文档。核验下载文件请使用 [v0.1.0 发行页](https://github.com/Lilier-Studio/LilierAudio/releases/tag/v0.1.0) 的 `SHA256SUMS.txt` 和 `FILES.csv`。

## 发布前测试包及授权范围

| 项目 | 核验结果 |
| --- | --- |
| 交付 | LilierAudio-v0.1.0-win-x64-portable.zip，68,352,705 字节。解压后 418 个文件，150,587,354 字节 |
| SHA256 | `A6D244AFE995E0245BB2D9FD341CBB14760339DB89AB507B0F504D90EAFA01D6` |
| 运行时 | 395 个框架文件合计 146,202,160 字节，不含编译后的应用宿主。自包含 .NET 10.0.16 / WPF，普通权限，无安装程序 |
| 外部应用包 | NuGet 直接 0，传递 0。测试工具包 0。未引入 NAudio、FFmpeg、额外驱动、在线 SDK 或第三方 UI 框架 |
| OGG 原生组件 | 两项经批准的上游依赖。libogg 1.3.6 负责封装和校验，libvorbis 1.3.7 负责 Vorbis 编解码并依赖 libogg。以一个 LilierAudio.Ogg.dll 提供，885,248 字节。两份 BSD-3-Clause 原文随包附带 |
| OGG 构建 | MSVC 14.44.35207，编译器 19.44.35230.0，Windows SDK 10.0.26100.0。静态链接发行版运行库，直接导入只有 KERNEL32.dll。未使用存在两项已知公告的 vorbisfile.c。MSVC 数值转换诊断说明见 [增补审查](OGG_REVIEW.md) |
| 编译 | 官方 SDK 10.0.405、内置 NuGet 7.9.1-rc.57119，锁定 6 个项目。Release 0 错误、0 警告 |
| Windows 原生组件 | MMDevice 与 WASAPI 提供设备和共享模式内录，WinMM waveOut 负责流式试听，Media Foundation 负责媒体解码、编码和封装，user32 注册热键。均由操作系统提供 |
| SDK 隐式组件 | NETCore、WindowsDesktop 运行时包及 NETCore Host 模板 10.0.16，用于无需安装的本地启动、基础类和桌面渲染。另有 ASP.NET Core 10.0.16 恢复包，仅构建机使用 |
| 核验 | 框架包 SHA512、微软和 NuGet 仓库签名、模板重建、13 份原文及声明、逐文件回读、SBOM 的 CycloneDX 1.6 官方 JSON Schema 验证通过 |
| 漏洞检查 | NuGet 官方 VulnerabilityInfo 两页共 358 个版本区间，四个框架和宿主包 ID 的 10.0.16 无已知匹配。公告时间截至 2026-12-27 09:31:58 UTC。不覆盖操作系统、全部编解码器和所有供应链风险 |

按负责人要求，允许修改自研源码，启动页须原样保留。「关于」中利莉尔文化传媒原有的署名、标识及权益声明须完整保留。见 [自研源码修改条件与品牌权益声明](../ASSET_LICENSE.md)。第三方许可独立适用，未为项目采用 MIT 或 GPL。微软 Windows 运行时含 .NET Library 与 Windows SDK 例外，对外分发前需复核用户及分发商条款、责任和地区性编解码专利。EXE 未签名，SmartScreen 可能提示。详情见 [开工审查](../DEPENDENCY_AUDIT.md)、[第三方声明](../THIRD_PARTY_NOTICES.md)、[素材范围](../ASSET_LICENSE.md) 与 [发行说明](RELEASE_NOTES.md)。

## 构建与便携验证

- 开发主机 Windows 10 22H2 x64 Build 19045，系统原有 .NET 6 / 8 运行时，无已安装的 .NET SDK。使用项目内经 SHA512 核对和 Authenticode 验证的微软 SDK ZIP，未做系统安装。该 Win10 版本已不在 [.NET 10 当前通用支持表](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md#windows)。
- 通过 `./scripts/package.ps1 -UseLocalFeed` 在本地生成，使用预取且锁定的微软包，同时联网查询公告和验签。未执行上传。AUDIT.txt 保留打包时的八次提交检查结果。源码归档另外包含最终验收记录。检查本地历史及暂存区常见密钥、个人目录和禁入文件模式，人工核对截图。ZIP 不含测试程序集、测试音频、调试符号、用户配置、密码、令牌或个人路径。输出旁附 AUDIT.txt、FILES.csv、SBOM.cdx.json、SHA256SUMS.txt。
- 另将 Git 归档解压至独立目录，用空 NuGet 缓存和相同框架源锁定恢复，指定相同 SourceRevisionId，编译六个工程并重跑 32 组核心测试。排除了原工作区与归档的清单换行差异。独立构建与实际交付 ZIP 的 418 个文件逐一比对，SHA256 全部一致。该项核验解压内容，未要求 ZIP 时间戳或 SBOM 序号相同。
- 用 `./scripts/smoke.ps1` 将 ZIP 解压到中文和空格目录，逐项比对 418 个文件的 SHA256。子进程 PATH 仅保留 Windows 和 System32，DOTNET_ROOT 及 DOTNET_ROOT_X64 指向不存在的目录。直接启动 EXE，实测 coreclr、hostfxr、hostpolicy、PresentationNative_cor3、wpfgfx_cor3 和 LilierAudio.Ogg 均从解压目录加载。窗口响应并正常退出。没有安装额外运行环境。本机仍有系统组件和旧版共享运行时，**干净 Windows 镜像测试仍未执行**。

## 启动页与品牌权益实测

[启动页](screenshots/splash.png) · [启动页回看](screenshots/splash-preview.png) · [设置与关于](screenshots/settings-brand.png)

启动页采用负责人提供的录音棚头图和透明白色品牌标识。原图及 WPF 内嵌资源逐一通过 SHA256 核验，摘要见 AUDIT.txt 及 [品牌资源清单](../assets/brand/README.md)。桌面参考截图未入包。由 WPF 在本机渲染，未新增依赖，也未增加网络请求。启动期间只枚举设备和探测格式，不启动录音。显示时间的设计目标为 1.35 至 2 秒，慢速探测可在工作区继续。

- 在 Windows 10 x64 上运行 `dotnet tests/WindowProbe/bin/Release/net10.0-windows/win-x64/WindowProbe.dll --splash`。实测 800×464 启动页、加载文案切换、预览声明和 574×684 设置页。点击「启动页」能打开相同预览，关闭预览后返回设置。已复查标识、角色、文字及关闭按钮。
- 初版在启动中关闭窗口时曾残留进程。调整 WPF 主窗口切换和退出顺序后，分别在启动页出现时、出现 550 毫秒后和进入主界面后关闭。三次均正常退出，退出码 0。
- 最终 ZIP 在隔离目录中启动，于 979 毫秒时观测到启动页、2,573 毫秒时观测到录音主窗口，相隔 1,594 毫秒。时间来自本机窗口轮询，包含调度误差。窗口响应正常且干净退出。未在其他显示缩放环境上验证。
- 修改条件通过文档和界面声明。打包校验两张内嵌图片及其他品牌资源，不提供防止第三方改写代码的技术保证。

## 中英文切换实测

[中文设置](screenshots/settings-brand.png) · [English settings](screenshots/settings-en.png) · [Splash](screenshots/splash-en.png) · [Preview](screenshots/splash-preview-en.png) · [Record](screenshots/record-en.png) · [Convert](screenshots/convert-en.png) · [Edit](screenshots/edit-en.png) · [小窗口转换](screenshots/small-convert-en.png) · [小窗口编辑](screenshots/small-edit-en.png)

- 在本机以 `WindowProbe.dll --english` 运行真实 WPF 窗口。依次预览英文并取消、保存英文、切回中文。检查主界面 133 个资源键及设置页 19 个资源键与英文逐项匹配。核对可见文案、工具提示、辅助功能名称与菜单选项，保留品牌中文署名、语言选项及用户文件名。系统设备名、原始错误文本和 Windows 对话框按钮可能沿用系统语言。
- 用单独的设置文件验证保存和读取。缺少语言字段或不支持的语言值回退到简体中文。从中文状态重新读取英文设置并创建启动页与新工作区，核对启动状态及录音、采样率选项。未改写真实用户的语言偏好。
- 英文界面下三份合成 WAV 经 OGG · Vorbis 转换后均可读取。测试覆盖倒计时及取消、静音分析、选区、试听、循环与缩放。保存中文后检查队列文件与结果、目标格式、码率和编辑选区保持不变。语言测试期间没有启动录音。另用中文 `--ogg` 和 `--splash` 复测。
- 通过窗口截图发现并修复默认设备标签未更新、英文全局快捷键文案被裁切的问题。复查 1120×736、1010×680、808×544 主窗口和 574×684 设置窗口。设置仅在录音、定时、转换、加载、恢复及导出等任务结束后可更改。

```powershell
. ./scripts/env.ps1
dotnet tests/WindowProbe/bin/Release/net10.0-windows/win-x64/WindowProbe.dll --english
```

## 自动测试与编解码

| 项目 | 结果 | 范围 |
| --- | --- | --- |
| LilierAudio.Tests | 32 通过，0 失败，0 跳过 | 语言切换、设备标识与编码器缓存、PCM、恢复、异常数据、中文与 Unicode、并发避让、取消、重采样、声道、静音、选区、增益、峰值保护、淡化、接缝、直拷和往返 |
| CaptureProbe --synthetic | 通过 | 1,440,000 个环形缓存样本逐一一致，左右 RMS 0.530330 / 0.176777，满幅指示触发。仅作离线验证 |
| MediaProbe | 270 通过，0 失败，8 组参数跳过 | 182 组 Ogg Vorbis、87 组系统音频往返，1 个 MP4 视频提取。另有 Ogg Opus 输入能力探测失败，未列入通过 |
| 极短音频单独诊断 | **12 个已知失败** | 48 kHz 下 4 帧及 1,024 帧的单、双声道 MP3、M4A、AAC 不能正确封装或回读。应用拦截失败输出，保留原始文件。建议使用 WAV |
| 界面回归 | 本机通过 | 3 份合成文件入队并转为 MP3，切换声道保留位深，静音选区、缩放、试听、循环接缝、修改效果停播、倒计时、暂停、跨页状态与自动停止 |

[自动测试输出摘要](evidence/regression.txt) 保留各组结果、跳过原因和公告检查时间。

WAV 可读取 PCM8/16/24/32 和 float32，写 PCM16/24 或 float32。整段不处理导出可逐字节保留受支持的同精度 WAV，包括 float32 超满幅余量。MP3 的 32/44.1/48 kHz 和 M4A、ADTS AAC 的 44.1/48 kHz 均通过单、双声道往返。16 bit FLAC 编码通过 44.1/48/88.2/96/192 kHz；8/16/22.05/32 kHz 各两组未提供所需编码类型，跳过。系统不提供 Ogg 输出封装器，使用本地 Xiph 组件完成 Ogg Vorbis 导入和导出。暂不支持 Opus 导出。[OGG 逐档实测](evidence/ogg.txt) 中 183 组通过含 1 组 MP4 提取。MP4 的 660 Hz 参考音频提取为 96,256 帧，中心一秒实测 660 Hz。详见 [参数矩阵、信号和时长](media.md) 及 [备选库审查](media-alternatives.md)。

### OGG 界面复测

[转换完成](screenshots/convert-ogg.png) · [小窗口](screenshots/small-convert-ogg.png) · [默认格式](screenshots/settings-ogg.png)

以 WindowProbe 的 `--ogg` 模式跑通三个合成 WAV 的实际队列转换，验证 OggS、Vorbis 标识和回读。重新在编辑器打开转换文件，并核对默认转换格式。已目检标准窗口、最小窗口与设置。仅包括单一 Vorbis 逻辑流，详见 [兼容范围](media.md)。

## 录音实机结果

下列硬件、长录和定时录音数据采自同版本增补 OGG 和启动页前的录音实现。本轮仅调整录音相关文案、设备名称显示和回溯文件名的语言，未重复一小时压力测试。

- 枚举 12 个播放和 7 个输入端点。默认端点 44,100 Hz 双声道，录音保留设备时钟。24 bit 环回低电平测试音左 997 Hz、右 1499 Hz 均检出，扣除约 0.7 秒暂停后时间误差 −4.643 毫秒，缓冲拒收 0，驱动不连续 0，未触发削波。
- 非默认空闲端点没有数据包时补静音 132,877 帧。回溯 15 秒保存 661,500 帧。64 KiB 测试上限触发 13 段。意外退出后从检查点 88,231 帧恢复到 104,615 帧。模拟消费停顿触发缓冲拒收 441 帧，自动停止并保住已接收的 113,369 帧。文件区域锁引发实际 I/O 错误后恢复 88,200 帧。故障注入不等于真实磁盘写满。
- 默认麦克风仅验证权限与时序，2.008 秒收到 88,200 包帧，未读取声音样本或保存语音。该项未验证音质。更多细节见 [录音与试听](capture.md)。

### 连续压力测试

| 轮次 | 实耗秒 | 回读秒 | 帧数 | 与实耗差 | 峰值工作集 | CPU 累计秒 / 单核均值 | 缓冲拒收 / 驱动不连续 / 削波 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| [首轮](evidence/stress-before.txt) | 3,602.017 | 3,602.1800 | 158,856,138 | +163.366 ms | 50.80 MiB | 3.156 / 0.088% | 0 / 0 / 无 |
| [复测](evidence/stress-final.txt) | 3,602.033 | 3,602.1809 | 158,856,179 | +147.677 ms | 51.01 MiB | 3.031 / 0.084% | 0 / 0 / 无 |

两轮均完整回读通过。首轮没有补帧，复测启动阶段补静音 41 帧。记录仅保留设备数量、信号规格、时间、计数和进程资源数据。已删除测试生成的长录音。

两轮分别为开发初版和优化后录音引擎。第二轮启动时的采集、设备、分段存储和 WAV 源码与构建版仅有设备源码末尾空行差异。两轮在独立进程内运行，时间部分重叠。默认 WASAPI 端点 44.1 kHz 双声道 float32。通过循环静音信号保持渲染流活跃，取包后不解引用真实音频指针，向同一有界队列交付全零样本，执行电平分析、WAV 写盘、周期刷头、停止校验和回读。CPU 为探针累计处理器秒数 / 实耗秒数，折合单核百分比。工作集包含探针与运行时，不含 WPF。设备时钟和墙钟略有偏差。长测评估采集时序及写盘稳定性，真实非静音信号质量使用上面的短时环回另验。

### 早期界面截图与复测

[录音](screenshots/record.png) · [录制中](screenshots/recording-silence.png) · [格式转换](screenshots/convert.png) · [音频处理](screenshots/edit.png) · [设置](screenshots/settings.png) · [小窗口转换](screenshots/small-convert.png) · [小窗口处理](screenshots/small-edit.png)

在真实 Windows 桌面运行 WindowProbe，使用应用的 WPF 窗口、控件事件与服务，按窗口渲染截图，设备名称和路径以通用文字显示。样本来自程序生成的扫频、脉冲和静音。早期设置页测试只传入 WAV 选项，本轮英文设置页和实际应用均使用探测结果。修正首次添加文件时进度条双向写入只读属性导致的崩溃、最小窗口间距、切页提示、回溯保存和时间边界等问题。复测 1120×736、1010×680、808×544。两次 10 秒延时、1 分钟限时测试均经历暂停、跨页和继续，实测输出 60.0821 秒与 60.0247 秒，后者 2,647,090 帧，逐样本为零。测试采用与长测相同的隐私处理。

从项目根目录运行已构建的测试程序，可用下列命令重做界面检查。它短暂使用播放端点并在 .work 下保存窗口截图，正常退场删除生成音频。

```powershell
. ./scripts/env.ps1
dotnet tests/WindowProbe/bin/Release/net10.0-windows/win-x64/WindowProbe.dll --timed
```

## 尚未验收与暂缓开放

- 未提供可用的独立干净 Windows、Windows Sandbox 或 Windows 11 测试环境。Windows N、真实高 DPI 跨屏、USB、蓝牙、麦克风听感、物理拔插、录音中实际切换默认设备、系统休眠、目录 ACL 拒写、磁盘真正写满、跨 3.8 GB 实际分段和全局热键冲突未实测。见 [后续复核流程](ACCEPTANCE.md)。
- 指定进程内录的 [系统版本门槛](https://learn.microsoft.com/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) 为 Build 20348。本机低于门槛，界面提示设备内录。新版系统仅检查异步激活入口，本版未实现进程列表、进程树隔离和目标退出，不宣称支持。混录及分轨待同步与漂移验证。未开放 LUFS，峰值标准化使用样本峰值。
- 未签名，授权与专利风险需在外发前单独确认。没有将跳过、诊断失败或未验证项目记录成通过。
