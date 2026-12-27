# 安全反馈与复核

当前版本为 v0.1.0。安全问题请私下联系利莉尔文化传媒项目负责人。如果没有私下联系方式，可在 [GitHub Issues](https://github.com/Lilier-Studio/LilierAudio/issues) 仅请求维护者提供私密反馈渠道。不要在公开位置发布真实录音、完整用户路径、设备标识、凭据、转储或疑似漏洞细节。私下报告时请附版本、Windows Build、最小重现步骤及错误码。

Report security concerns privately to the maintainers. If you need a private contact, ask for one in a GitHub issue without describing the vulnerability. Never post recordings, personal paths, device identifiers, credentials or memory dumps publicly.

- 应用无需管理员权限。请在普通用户的受信任目录解压完整包。不要从不可信来源补 DLL 或安装第三方声卡。应用只打开本地文件路径，所选网络映射目录可能触发 Windows 自身的网络访问。
- 处理外来媒体前确认来源可信。压缩媒体解析依赖系统媒体组件。及时安装 Windows 安全更新。便携包自带 .NET，不会自动受益于共享运行时的补丁，需要用复核后的新版本重建整个 ZIP。
- 日志只写入时间、固定上下文名、异常类别与 HRESULT。设置包含用户自选目录，最近文件记录默认只保存在内存，开启后会记住文件路径。应用正常退出清理试听和编辑缓存。异常退出后，检查录音目录的 .lilier-part 和系统临时目录的 Lilier-Edit-*.wav。
- 构建机使用锁定包和声明哈希，CI 权限只读。发现未登记组件、哈希不符、许可证缺漏、已知漏洞命中或历史隐私问题应停止分发并报告。历史扫描为启发式检查，不能替代人工复核。未经授权不得重写远端 Git 历史。
