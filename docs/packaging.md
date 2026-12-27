# Windows x64 便携包构建与审计

脚本仅生成本地文件，无上传、建库、推送、签名、安装或发布操作。用户直接解压运行，无需安装下面的开发工具。

## 开发机操作

1. 使用 Windows x64、PowerShell 7.4 以上、Git 和 [微软 .NET SDK 10.0.405 x64 ZIP](https://dotnet.microsoft.com/en-us/download/dotnet/thank-you/sdk-10.0.405-windows-x64-binaries-zip)。用 `Get-FileHash -Algorithm SHA512` 核对 [开工审查](../DEPENDENCY_AUDIT.md) 中的散列，解压到项目下的 `.work/dotnet/`，也可使用 PATH 中的同版本 SDK。编译 Ogg 模块另需具备许可的 Visual Studio 2022 或相应 Build Tools，含 x64 MSVC v143 14.44 系列和 Windows SDK 10.0.26100.0。脚本不会另装工具。不要把 SDK 或编译器一起分发。
2. 关闭正在使用本工程 Release 编译输出的应用和测试进程，在项目根目录运行下列命令。默认联网从 NuGet.org 锁定恢复、验证证书并检查已知漏洞，网络或验证失败返回非零退出码。脚本将临时打包目录和 NuGet 缓存隔离在 `.work/`。

   ```powershell
   pwsh -NoProfile -File scripts/package.ps1
   ```

3. 如已从 [NuGet 官方源](https://api.nuget.org/v3/index.json) 预取下表三个同版本的原始签名 nupkg，直接放在 `.work/feed/`，可加 `-UseLocalFeed`。此选项仅更换恢复源，仍联网验签及查询漏洞公告。无网络的内部复现可显式加 `-Offline`，同样使用该目录。此时仅核验已登记 SHA512、不重查签名证书和公告，AUDIT.txt 标记跳过，禁止作为正式发行依据。CI 不接受这两个选项。
4. 成功后检查 `dist/AUDIT.txt` 和测试标准输出。若命令失败，请勿使用先前遗留在 dist 的旧文件作为本次结果。每次成功仅更新本次管理的五个交付文件，不会批量收集 dist 中的其他内容。

| 产物 | 用途 |
| --- | --- |
| LilierAudio-v0.1.0-win-x64-portable.zip | 应用、自包含框架、中英文说明、品牌范围、第三方声明及上游许可 |
| FILES.csv | ZIP 内各文件的相对路径、字节数、SHA256 及来源 |
| SBOM.cdx.json | [CycloneDX 1.6 JSON](https://cyclonedx.org/docs/1.6/json/) 的运行时组件和依赖图，根组件散列为 ZIP 的 SHA256 |
| AUDIT.txt | UTC 时间、版本、数量、实际体积、内嵌品牌图片 SHA256、Git 历史与已知漏洞检查范围 |
| SHA256SUMS.txt | 上述四项的 SHA256，与 ZIP 分离以避免自引用 |

本地完整交付时，另用 `git archive` 导出 LilierAudio-v0.1.0-source.zip，并将源码散列追加到清单。脚本重新打包只生成上表四个散列，如需同时交付源码，应从相应提交重新归档并更新第五个散列。

GitHub Release 附件包括便携 ZIP、FILES.csv、SBOM.cdx.json 和独立的 SHA256SUMS.txt。公开清单只列前三项的散列。AUDIT.txt 保留在本地，GitHub 按版本标签自动提供源码。下方脚本供本地完整目录使用。

完成打包后可在同一根目录独立核对散列。应从可信渠道获取校验值，散列校验不能替代发行者的数字签名。

```powershell
$ErrorActionPreference = 'Stop'
$lines = @(Get-Content -LiteralPath dist/SHA256SUMS.txt)
$required = @('AUDIT.txt', 'FILES.csv', 'LilierAudio-v0.1.0-win-x64-portable.zip', 'SBOM.cdx.json')
if ($lines.Count -eq 5) { $required += 'LilierAudio-v0.1.0-source.zip' }
$names = @($lines | ForEach-Object { ($_ -split '  ', 2)[1] })
if ($lines.Count -ne $required.Count -or (Compare-Object $required $names)) { throw '清单文件名或条数异常' }
foreach ($line in $lines) {
    if ($line -notmatch '^([A-Fa-f0-9]{64})  ([A-Za-z0-9.-]+)$') { throw '散列格式错误' }
    $expected = $Matches[1]
    $file = Join-Path dist $Matches[2]
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $expected) { throw "文件校验失败 $file" }
}
```

## 固定依赖与证据

解决方案中的两个产品工程和四个测试工程的直接及传递 NuGet PackageReference 数量均为零。格式转换另含两项经批准的第三方原生源码依赖。SDK、编译器、NuGet、PowerShell 和 Git 均仅在开发端使用。SDK 由 global.json 禁用版本滚动，NuGet 采用 SDK 所带的 7.9.1-rc.57119，脚本核对包括提交标记的完整版本。全部工程使用 packages.lock.json 和 `--locked-mode`，恢复前检查锁文件，恢复后按 project.assets.json 校验只引用已审查的项目。

框架隐式下载项在 project.assets.json 的 downloadDependencies 中列出，不能只看 packages.lock.json。下列微软包固定 10.0.16。三份下载包在 scripts/package.ps1 中各自锁定整个 nupkg 的 SHA512，并由 `dotnet nuget verify --all` 核验签名。SDK 内宿主模板另锁 SHA256。

| 组件 | 进入 ZIP 的范围 |
| --- | --- |
| [Microsoft.NETCore.App.Runtime.win-x64](https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.win-x64/10.0.16) | 基础运行时和原生组件，WindowsBase 由 WPF 实现替换 |
| [Microsoft.WindowsDesktop.App.Runtime.win-x64](https://www.nuget.org/packages/Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.16) | RuntimeList.xml 中 WPF 及共享项，包含本地化资源 |
| [Microsoft.AspNetCore.App.Runtime.win-x64](https://www.nuget.org/packages/Microsoft.AspNetCore.App.Runtime.win-x64/10.0.16) | SDK 恢复图隐式项，未引用 ASP.NET 应用框架，不随包分发。[源码](https://github.com/dotnet/aspnetcore/tree/v10.0.16) 与 [MIT 许可](https://github.com/dotnet/aspnetcore/blob/v10.0.16/LICENSE.txt) 归 .NET Foundation 等权利人 |
| [Microsoft.NETCore.App.Host.win-x64](https://www.nuget.org/packages/Microsoft.NETCore.App.Host.win-x64/10.0.16) | 来自已核验 SDK 中的 apphost.exe 模板，其资源由 SDK 按本应用程序集生成。无单独下载的宿主包 |

上游微软 Windows 二进制的例外条款、版权、源提交和原文见 [第三方声明](../THIRD_PARTY_NOTICES.md)。runtime 与 windowsdesktop 的许可直接提取自签名包，综合声明及条款取自 SDK ZIP，WPF 与 Windows Forms 许可和声明来自各自 v10.0.16 标签。Microsoft-NET-Library.html 保持原始编码。Microsoft-Windows-SDK.html 保留微软官网英文及法文条款正文，去除导航和脚本，把相对链接解析为官方绝对地址。Git 对 licenses 目录禁用换行转换。更新时必须重审权利义务、版本、签名、清单和散列。

## 启动页与品牌权益

允许按[自研源码修改条件与品牌权益声明](../ASSET_LICENSE.md)修改自研源码。不得修改、删除、跳过、隐藏或替换启动页。关于页面须保留利莉尔文化传媒原有的署名、标识和权益声明。品牌素材仅限在 Lilier Audio 中原样展示。本声明未授予再分发或商业使用许可。

打包前按[品牌资源清单](../assets/brand/README.md)核对四个源文件的 SHA256。发布后，脚本只读检查 `LilierAudio.dll` 的 WPF 资源表，分别核对 `splash.png` 与 `lilier-white.png` 内嵌数据和原图的 SHA256。文件缺失或散列不符都会阻断打包。便携包内没有单独的 PNG，修改条件与品牌权益声明随包保留。

散列检查覆盖图片内容。验收时还需启动便携版，确认启动页实际展示并正常进入主窗口，再打开关于页面核对署名、标识和权益声明。

## Ogg Vorbis 组件

- [增补审查](OGG_REVIEW.md) 登记了 libogg 1.3.6 与 libvorbis 1.3.7。原始 ZIP 的 SHA256 见 SBOM 的 source-distribution 条目。构建只读取 `native/vendor/` 中列入白名单的源码。两份 Xiph COPYING 原文分别随源码和便携包提供，均为 BSD-3-Clause。
- [原生构建脚本](../scripts/build-ogg.ps1) 固定 `native/vendor.sha256` 的摘要，逐个核对 72 个文件。编译 23 个上游 C 源文件及本地 `native/ogg_bridge.c`，生成一个 `LilierAudio.Ogg.dll`。打包脚本强制重建并核对生成记录的源码指纹、编译器版本、导入表及二进制散列。应用输出、发布目录和最终 ZIP 的 DLL 必须与此次生成文件的 SHA256 一致。模块只允许直接导入 KERNEL32.dll。
- 桥接 DLL 采用 [MSVC 发布版 /MT](https://learn.microsoft.com/en-us/cpp/c-runtime-library/crt-library-features?view=msvc-170)，静态链接 MSVC CRT 启动代码、VCRuntime 及 Windows SDK 的 UCRT。SBOM 分别记录工具集和 SDK 版本，首次运行无需再安装 VC++ 运行库。需按实际开发工具版本核对 [Visual Studio 许可](https://visualstudio.microsoft.com/license-terms/)、[可分发代码清单](https://learn.microsoft.com/en-us/visualstudio/releases/2022/redistribution) 和 [Windows SDK 条款](https://learn.microsoft.com/en-us/legal/windows-sdk/license)。不分发原始 .lib、调试运行库或其他编译工具。根据 [微软部署说明](https://learn.microsoft.com/en-us/cpp/windows/deployment-in-visual-cpp?view=msvc-170)，静态运行库的修复需要重新编译和分发程序。
- NuGet 漏洞查询不覆盖这些原生组件。SBOM 保留 [CVE-2026-137078](https://security-tracker.debian.org/tracker/CVE-2026-137078) 和 [CVE-2026-137079](https://security-tracker.debian.org/tracker/CVE-2026-137079) 的影响判断，仅针对当前排除了 `lib/vorbisfile.c` 和相应接口的源码子集。不能将此结论推广至完整上游版本或其他漏洞。发版前还需复核上游公告和静态运行库更新。

## 构建与阻断条件

- [Windows 工作流](../.github/workflows/windows.yml) 仅授权读取内容。唯一引用的 Action 为 GitHub 官方 [actions/checkout v7.0.1](https://github.com/actions/checkout/commit/3d3c42e5aac5ba805825da76410c181273ba90b1)，固定已核对的完整提交，© GitHub, Inc. and contributors，[MIT](https://github.com/actions/checkout/blob/3d3c42e5aac5ba805825da76410c181273ba90b1/LICENSE)。它使用托管运行器提供的 Node 24 取源码，不保留凭证。[自身依赖](https://github.com/actions/checkout/blob/3d3c42e5aac5ba805825da76410c181273ba90b1/package-lock.json) 仅供该 Action 使用。项目开发和程序运行均不需要安装 Node。工作流从微软下载固定 SDK，先校验再解压，最后调用同一打包脚本，无自动上传步骤。
- Git 检查覆盖可见分支和标签的完整历史与暂存区，扫描录音、私钥、用户配置、构建产物等文件名，以及文本中的常见密钥模式和用户路径。浅克隆拒绝打包。没有 .git 的本地源码副本允许内部复现并标注未检查历史，CI 要求具有历史。自动检查有漏报可能，外发前须人工复核提交者信息、图像、敏感资料及授权。出现疑点时报告负责人，禁止擅自重写历史。
- 在线模式启用 [NuGetAudit](https://learn.microsoft.com/en-us/nuget/concepts/auditing-packages) 的全部传递项，并将恢复警告按错误处理。对四个隐式框架及宿主 ID 另外读取 NuGet 的 [VulnerabilityInfo 索引及全部数据页](https://learn.microsoft.com/en-us/nuget/api/vulnerability-info)，使用同一 SDK 中 NuGet.Versioning 的版本区间规则判断。不可访问或命中任何已知区间即停止。该结果不涵盖操作系统、系统编解码器和整个工具链的所有安全问题。
- Release 从头编译，不附调试符号。运行 LilierAudio.Tests、CaptureProbe 的 `--synthetic` 模式及 MediaProbe，跳过的编解码参数单独列出。WindowProbe 仅编译。实机录音和界面截图单独记录。所有测试、脚本与生成的音频都不进入 ZIP。
- 按签名包内部 RuntimeList.xml 枚举部署目标，并直接从 nupkg 计算每项 SHA256。395 个 .NET 运行时文件合计 146,202,160 字节，另计应用宿主和原生 Ogg 模块。逐一对比编译输出，使用同一 SDK 和固定模板独立再生成宿主并核对散列。校验应用 deps.json、runtimeconfig.json、13 份许可和声明。只添加明确指定的三份项目文档，核对所有其余文件，拒绝未知项、缺件、重解析点和可疑私密内容。
- 压缩后重新打开 ZIP，核对路径、重复项、大小和 SHA256。写入 dist 后再次校验 ZIP。清单与 SBOM 在压缩包旁单独交付。文件时间、审计时间与 SBOM 序号会变化，复核不同构建时应以逐文件清单及源码提交为准。

本地检查无法替代 GitHub 托管环境、干净 Windows 和真实设备验收。正式发布还需负责人确认外部分发授权、微软分发条款、专利风险和公开操作。
