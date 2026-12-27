# 系统编解码、Ogg Vorbis 与 DSP 实测

2026-12-27，Windows 10.0.19045 x64，.NET 10.0.16，Release。结果只代表这台机器。Windows N、其他 Windows 版本、其他编解码器组合和带保护内容未验证。所有样本均为程序生成，测试目录在结束后清理。

## 实测功能

| 格式 | 输入 | 输出 | 本机可用参数 |
| --- | --- | --- | --- |
| WAV | 8/16/24/32 bit 整数 PCM，32 bit float | 16/24 bit PCM，32 bit float | 原生读写，不依赖系统媒体组件 |
| MP3 | 通过 | 通过 | 32/44.1/48 kHz，单声道 48、56、64、80、96、112、128 kbps，双声道 96、112、128、160、192、224、256、320 kbps |
| M4A | 通过 | AAC-LC，MPEG-4 容器 | 44.1/48 kHz，单或双声道，96、128、160、192 kbps |
| AAC | 通过 | AAC-LC，ADTS 流 | 同上 |
| FLAC | 通过 | 16 bit，见下文 | 44.1/48/88.2/96/192 kHz，单或双声道。8/16/22.05/32 kHz 未枚举到目标类型，各两组跳过 |
| MP4 | 提取首条音轨通过 | 不提供视频输出 | 用系统 H.264 编码器生成 160×128、10 fps、2 秒灰阶视频，附 48 kHz 单声道 AAC 660 Hz。转换到 16 bit WAV 后得到 96,256 帧，中心一秒测得 660 Hz |
| Ogg Vorbis | 通过 | 单声道与双声道，名义 VBR | 8/11.025/12/16/22.05/24/32/44.1/48 kHz 共 182 组参数。见 [逐项记录](evidence/ogg.txt) |
| Ogg Opus | 依系统尝试，本机不列为支持 | 无 | [系统检查和独立库备选](media-alternatives.md) |

### OGG 转换

本机没有 Windows Ogg 封装器。程序以随附的 [libogg 和 libvorbis](OGG_REVIEW.md) 编码及解码 Vorbis。核心 API 按浮点帧分块处理，编码时把非有限值置零并限制在 ±1，超过满幅的输入由转换器计数。应用选择码率后使用名义目标，实际码率依声音内容而变。低采样率、单声道或混合队列只列可用档位。输出提交前从头到尾解码并核对帧数。同格式直拷先检查整条音轨，避免把损坏的中间页复制成成功结果。

支持单一逻辑流，解码最多 8 声道，8–192 kHz。当前要求文件完整且有 EOS，最大 64 GiB、7 天、单包 1 MiB、设置包 128 KiB。链式流、多流和大型标签可能被拒。输出单声道或双声道，下拉列表提供 8/16/22.05/32/44.1/48 kHz，保持原始时还支持 11.025/12/24 kHz。高采样率输入请指定 44.1 或 48 kHz。

复测运行 `dotnet tests/MediaProbe/bin/Release/net10.0-windows/MediaProbe.dll --ogg`。在默认的系统能力与 MP4 探测之后，检查 182 组 Ogg Vorbis 参数。每个测试单独读取 OggS 页和 Vorbis 标识包中的声道、采样率和名义码率。两秒样本回读帧数须精确一致，同时核对峰值和稳定区频率。另执行核心用例，覆盖 1、4、1,024、4,097 帧极短片段，转码和重采样，重复名称、文件取消、自动直拷、损坏中间页、截断和链式输入。

系统能力按扩展名、采样率和声道数组合分别检测，首次探测后在进程内缓存。程序查询 [MFTranscodeGetAudioOutputAvailableTypes](https://learn.microsoft.com/windows/win32/api/mfidl/nf-mfidl-mftranscodegetaudiooutputavailabletypes)，排除需解锁的变换器，再用本机实际编码器完成正弦样本写入、[容器封装](https://learn.microsoft.com/windows/win32/api/mfreadwrite/nf-mfreadwrite-mfcreatesinkwriterfromurl)、文件头检查及解码。结果是程序可用参数的子集。缺少 Windows 媒体组件或探测文件无法写入时不开放对应参数，程序不下载组件。系统组件或临时目录可用性变更后需重启应用再测。

[MP3](https://learn.microsoft.com/windows/win32/medfound/mp3-audio-encoder)、[AAC](https://learn.microsoft.com/windows/win32/medfound/aac-encoder) 和本版 FLAC 的编码输入为 16 bit PCM。更高位深或浮点输入先舍入至 16 bit，超范围饱和。FLAC 的无损性仅针对送入编码器的 16 bit 数据。已满足参数的同格式直拷可以保留原文件字节。ADTS 写入采用 [系统 ADTS 封装](https://learn.microsoft.com/windows/win32/api/mfidl/nf-mfidl-mfcreateadtsmediasink)。导入和解码使用本地文件字节流，禁用其他轨道，只选择第一个音频流。解码请求优先使用浮点，失败时尝试 PCM16。

## 复测命令

在项目根目录使用已锁定的 .NET SDK 10.0.405。首组测试不访问音频设备。扩展探测项目通过链接本项目 MediaNative.cs 调用测试所需的系统接口，不进入应用发行包。

```powershell
. ./scripts/env.ps1
dotnet restore tests/LilierAudio.Tests --locked-mode
dotnet run --project tests/LilierAudio.Tests -c Release --no-restore
dotnet restore tests/MediaProbe --locked-mode
dotnet run --project tests/MediaProbe -c Release --no-restore
```

- 核心测试 31 组通过，0 失败，0 跳过。覆盖 WAV 采样值、奇数字节填充、同参数及不处理导出字节一致（含 float32 高于满幅的样本）、陈旧头部及残帧恢复、非法输入、Unicode 路径、防覆盖、并发提交、取消清理、拼接、重采样、声道转换、选区分割、静音检测、增益限制、峰值标准化、淡化、接缝和编解码。48 kHz 双声道 1 kHz、峰值 0.5 的一秒信号转换为 44.1 kHz 单声道，得到 44,100 帧，正向过零计数 999，RMS 0.353553。48 kHz 转 16 kHz 的 250–5250 Hz 一秒扫频，排除前后各 100 帧后相对解析波形的最大绝对误差为 0.0000151。
- MediaProbe 的 Windows 系统格式测试结果如下。MP3 45 组、M4A 16 组、ADTS AAC 16 组、FLAC 10 组，共 87 组音频往返通过。另有 1 组 MP4 视频提取通过。合计 88 通过、0 失败、8 组 FLAC 编码参数跳过。加上 182 组 Vorbis 后共 270 组通过，8 组低采样率 FLAC 跳过。Opus 容器未通过独立探测。测试使用两秒 PCM16 精度的正弦波，左声道 440 Hz，右声道 997 Hz，单声道为 440 Hz。按不齐整的块长读写，检查采样率、声道、覆盖保护、文件大小量级、时长、峰值和中心一秒的过零频率。FLAC 每个样本均与输入一致。
- 初版用短脉冲试编码，单声道 ADTS 被系统误判为不受支持。改成 16,384 帧自生成正弦信号后单声道 8 组全部成功。MP3 起止填充附近有微小振铃，频率测量改用稳定区间，时长及削波检查仍覆盖整个输出。

### 48 kHz 双声道两秒样本

| 编码 | 文件字节 | 系统元数据估计帧数 | 实际解码帧数 | 左 / 右频率 Hz | 样本峰值 |
| --- | ---: | ---: | ---: | ---: | ---: |
| MP3 128 kbps | 33,071 | 97,920 | 97,392 | 440 / 997 | 0.25361 |
| M4A 128 kbps | 33,608 | 96,256 | 96,256 | 440 / 997 | 0.25450 |
| ADTS AAC 128 kbps | 33,180 | 98,057 | 96,256 | 440 / 997 | 0.25450 |
| Ogg Vorbis 128 kbps VBR | 13,003 | 96,000 | 96,000 | 440 / 997 | 0.25804 |
| FLAC 16 bit | 70,449 | 96,000 | 96,000 | 440 / 997 | 0.25000 |

元数据提供进度估计，实际读取持续到解码器报告结束。有损编码常产生延迟和补帧，需要精确剪辑时建议保留 WAV。系统对极短片段有限制。额外运行 `dotnet run --project tests/MediaProbe -c Release --no-restore -- --short`，48 kHz 下 4 帧和 1,024 帧的 MP3、AAC、M4A 单双声道试验出现封装失败或系统不能回读，合计 12 个已知失败。8,192、16,384、48,000、96,000 帧均可回读。FLAC 在这些长度均可回读，短片段的时长元数据可能为零。该诊断模式遇到失败返回非零，不能视为通过。应用的转换流程在原子提交前会先回读校验，失败时保留源文件并清理临时输出。
