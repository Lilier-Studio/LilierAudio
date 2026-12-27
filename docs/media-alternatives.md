# Ogg Vorbis 与 Opus 的独立库备选审查

以下为开发初期的备选评估。2026-12-27，负责人已确认 [OGG 增补方案](OGG_REVIEW.md)，实际使用 libogg、libvorbis 和同源 vorbisenc。Opus 未引入。

## 系统结果

Windows 10 build 19045 x64，使用 `tests/MediaProbe` 的 `--p1` 模式。按 Windows SDK 的 MFAudioFormat_Vorbis 和 MFAudioFormat_Opus 子类型调用 [MFTEnumEx](https://learn.microsoft.com/windows/win32/api/mfapi/nf-mfapi-mftenumex)，随后为两个后缀尝试创建系统输出容器。

| 请求 | 解码变换器 | 编码变换器 | 系统写入容器 |
| --- | ---: | ---: | --- |
| .ogg / Vorbis | 0 | 0 | 0xC00D36D5，MF_E_NOT_FOUND |
| .opus / Opus | 1 | 0 | 0xC00D36D5，MF_E_NOT_FOUND |

另按 [Ogg Opus 格式](https://www.rfc-editor.org/rfc/rfc7845) 生成单声道两秒静音测试页，系统读取流时返回 0xC00D36C4，未能识别该媒体容器。没有外部参考解码器交叉验证该样本，也没有独立 Vorbis 文件实测。即使系统能解码某种分组，实际文件仍需要对应的容器解析器。应用对输入按本机能力尝试，导出暂不开放。不会自动下载扩展，不以改名模拟格式转换。

## 若后续必须兼容

| 候选组件 | 用途与依赖 | 原始许可与版权 |
| --- | --- | --- |
| [libogg 1.3.6](https://github.com/xiph/ogg/tree/v1.3.6) | Ogg 页面封装及拆包。基础 C 库，无额外音频编解码库要求 | [BSD-3-Clause](https://github.com/xiph/ogg/blob/v1.3.6/COPYING)，© 2002 Xiph.org Foundation |
| [libvorbis 1.3.7](https://github.com/xiph/vorbis/tree/v1.3.7) | Vorbis 编解码，依赖 libogg，编码端还需同源 vorbisenc 代码，可选 vorbisfile | [BSD-3-Clause](https://github.com/xiph/vorbis/blob/v1.3.7/COPYING)，© 2002–2020 Xiph.org Foundation |
| [libopus 1.6.1](https://github.com/xiph/opus/tree/v1.6.1) | Opus 分组编解码，本身不处理 Ogg 容器。文件路径还需 libogg 及正确的流头、预跳过、粒度位置和结尾裁切逻辑 | [BSD-3-Clause 及专利说明](https://github.com/xiph/opus/blob/v1.6.1/COPYING)，© 2001–2023 Xiph.Org、Skype、Octasic、Jean-Marc Valin、Timothy B. Terriberry、CSIRO、Gregory Maxwell、Mark Borgerding、Erik de Castro Lopo、Mozilla、Amazon |

两种格式都做时需至少三个上游组件。即使静态链接成同一 DLL，仍须分别登记和审查，超出首发默认预算。建议继续使用系统路径。若后续获批，优先从 [Xiph 源码包与摘要](https://www.xiph.org/downloads/) 和 [Opus 发行页](https://opus-codec.org/downloads/) 取固定版本源码，自行构建 x64 薄 C 接口供 P/Invoke 使用。避免命令行工具、网络模块、模型权重、未审计预编译二进制及额外封装包。若需要 opusfile 或 libopusenc，需另审其依赖、编译开关与许可。审核最终原生库依赖表、C 运行库再分发条件、上游安全更新、源码哈希和实际构建参数后才能决定是否接纳。

再分发需保留各自完整版权、条件和免责声明，二进制包应同时带原始许可，不可暗示上游或贡献者为本项目背书。Vorbis 的[上游介绍](https://www.xiph.org/vorbis/)和 Opus 的[专利许可](https://opus-codec.org/license/)需与版权许可分开核对，尤其留意 Opus 的专利诉讼终止条件。以上不构成对全部司法辖区的无专利风险保证。
