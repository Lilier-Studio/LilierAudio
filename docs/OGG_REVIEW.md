# OGG 转换授权与实现记录

2026-12-27 · 范围仅为格式转换中的 Ogg Vorbis · 本次依赖审查批准引入两项依赖，版本发布另行确认

## 系统复测

在 Windows 10 x64 Build 19045、.NET 10.0.16 上重跑现有 MediaProbe 的 `--p1` 探测。Vorbis 解码器和编码器均为 0，Ogg 写入接口返回 0xC00D36D5。Opus 解码器 1 个，编码器 0 个，同样缺少封装器。[微软原生媒体格式清单](https://learn.microsoft.com/windows/win32/medfound/supported-media-formats-in-media-foundation) 也未列出 Ogg 写入支持。仅在菜单中加后缀不能完成转换。

## 新增的两项依赖

下表摘要对应 [Xiph 官方下载页](https://www.xiph.org/downloads/) 的 ZIP 源码包。既有 [备选库审查](media-alternatives.md) 记录源码仓库、版权与专利说明。

| 组件 | 使用范围 | 许可 | 源码 ZIP 的 SHA256 |
| --- | --- | --- | --- |
| [libogg 1.3.6](https://github.com/xiph/ogg/tree/v1.3.6) | Ogg 页面、分包与校验 | [BSD-3-Clause](https://github.com/xiph/ogg/blob/v1.3.6/COPYING) | `e347b59c29e8f938bb48b2fda5da02f2d5d97316c004abaa76e171cf4a2fbdd7` |
| [libvorbis 1.3.7](https://github.com/xiph/vorbis/tree/v1.3.7) | Vorbis 编解码及 vorbisenc，依赖上行 libogg | [BSD-3-Clause](https://github.com/xiph/vorbis/blob/v1.3.7/COPYING) | `57c8bc92d2741934b8dc939af49c2639edc44b8879cba2ec14ad3189e2814582` |

按两个上游组件计数，超出原始默认预算。使用本机已有的 MSVC x64 从已校验源码构建一个本地原生模块。不开启 Opus，不引入 FFmpeg、命令行工具或 NuGet 封装。仅开发机构建需 C 编译器。用户端应保持离线、解压即用。源码包与便携包均需保留两份上游原始版权、许可条件和免责声明，不得暗示上游背书。[工具链、静态运行库和导入表](packaging.md) 单独核验，SBOM 分别登记两个上游组件。

## 安全与验收

[Debian 漏洞记录](https://security-tracker.debian.org/tracker/source-package/libvorbis) 列出的 [CVE-2026-137078](https://security-tracker.debian.org/tracker/CVE-2026-137078) 和 [CVE-2026-137079](https://security-tracker.debian.org/tracker/CVE-2026-137079) 涉及 libvorbis 1.3.7 中的 `lib/vorbisfile.c`。方案明确排除该文件及其寻址接口，仅使用顺序编解码。仍需关注上游公告，不能由此断言其他代码无漏洞。

构建使用 [已锁定的源码子集](../native/vendor.sha256)，保留原始字节，23 个 C 编译单元和所需头文件均取自上述校验过的 ZIP。自研桥接以 /W4 /WX 编译。未改动的上游代码初次构建在 MSVC 19.44 上有 99 条 C4244、6 条 C4305 数值转换诊断，仅对上游编译单元免除这两项，其他启用的警告视为错误。原生 DLL 仅直接导入 KERNEL32.dll。

实测覆盖真实 OggS 容器和 Vorbis 流头、单声道与立体声、44.1 和 48 kHz、回读帧数与声道频率、中文路径、重名、取消、损坏输入和原件保护。检查格式下拉框、实际队列转换和便携版启动。原有录音功能不变，未获批准不得公开仓库或发布版本。
