# Lilier Audio v0.1.0 · 本地草稿

**状态为内部验收，未经负责人授权请勿发布。** 未创建远程仓库或 GitHub Release。

面向 Windows x64 的中英双语离线音频工具。选取系统播放设备或麦克风录制 WAV，剪去首尾静音并试听效果，按需批量导出音频。录音和编辑保留原件，支持本地 Ogg Vorbis 导入和导出，其他压缩格式按 Windows 编解码能力提供。

默认使用简体中文，在设置中切换语言后无需重启。For English, press **Ctrl+,** and select **语言 / Language → English → Save**. See the [English guide](../README_EN.md).

启动时展示利莉尔文化传媒的头图和白色品牌标识，随后自动进入录音工作区。图片已内嵌，离线可用。

### 候选附件

- LilierAudio-v0.1.0-win-x64-portable.zip，完整解压后运行 LilierAudio.exe。
- SHA256SUMS.txt、FILES.csv、SBOM.cdx.json 和 AUDIT.txt，分别用于哈希核验、逐文件来源检查、组件识别与构建复核。

### 使用前须知

本版包含 .NET 10.0.16 与 Windows 桌面框架，不另装驱动。EXE 暂未签名，SmartScreen 可能提示，请核实来源。已在 Windows 10 Build 19045 x64 上实测。系统 N 版、不同版本音频驱动和不同编解码器组合可能表现不同。极短片段优先保留 WAV。FLAC 编码使用 16 bit PCM 输入。有损音频存在编码延迟或末尾填充。

当前不提供应用级内录、混录、分轨、LUFS 或 Opus 导出。请只处理有权处理的音频。软件不提供版权许可或绕过受保护媒体的能力。

### 源码修改与品牌权益

允许修改自研源码，但不得修改、删除、跳过、隐藏或替换启动页。关于页面须保留利莉尔文化传媒原有的署名、标识和权益声明。品牌素材仅限在 Lilier Audio 中原样展示。见[相关声明](../ASSET_LICENSE.md)。软件再分发及品牌商业授权另行约定，[第三方许可](../THIRD_PARTY_NOTICES.md)分别独立适用。

### 发布前待负责人处理

确认拟对外分发的内容及相应授权，核对微软二进制外部分发条款及专利适用性，补齐 [测试报告](TEST_REPORT.md) 中的硬件和干净系统验证，复查实际 CI、签名计划和外发包哈希。公开仓库、推送及正式 Release 均需要单独明确授权。
