# 对话文件助手 / Chat File Finder · 2.8.0-preview.3

**Windows x64 轻量预览版。** 本项目由独立开发者维护，用于检索 Codex 桌面版在本机保存的会话文件，与 OpenAI 没有隶属或背书关系。[下载轻量版 EXE](https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v2.8.0-preview.3-lite)。需要 [.NET 10 桌面运行时 x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)，无需编译。当前未提供公网更新服务。[私密报告安全漏洞](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new)。

## 试用前请确认

- **程序与校验**　应用名为 Chat File Finder，文件名为 `ChatFileFinder.exe`。EXE 尚无 Windows Authenticode 发行签名。Windows 可能警告或拦截。只从可信渠道取得文件，核对来源与摘要，不要关闭安全保护。本次附带的 SHA256SUMS.txt 可用于校验文件内容。
- **单独安装**　将 EXE 保存到新的本地文件夹。新名称使用独立的偏好目录和更新标识。旧版的快捷方式、联网许可和监测开关没有迁移。请勿覆盖旧版或在不同产品通道之间套用更新包。
- **文件范围**　输入关键词后按回车，或点「最近交付」，筛选选中项目最近 12 个会话的交付记录。首先显示优先线程所属项目，如未指定则显示最近记录所属项目。可在文件中心切换项目。点「从对话选文件」查单次对话。不会扫描整台电脑，移走的文件不一定能找回。重名时核对目录再打开。
- **诊断和隐私**　模型监测初始关闭。它需要受支持的商店版和一次全新启动。已有任务不会被接管。诊断进程在内存中可能接触完整输入和输出。敏感任务建议保持关闭。模型标识不一致不足以确认后台改道。未读取原始 WebSocket 握手头。
- **用量与联网**　本地统计只包含读到的记录，不能用于精确计费。缓存包含在输入内，推理包含在输出内。额度缺失时不推算。手动账户检查及刷新额度可能联网。升级只检查本地签名目录。
- **兼容性**　仅提供 Windows x64 桌面版本。未知核心保留普通启动，诊断暂停。尚未完成独立 Windows 用户、当前真实登录桌面冷启动、长期运行和实际多屏实测。macOS 和 Linux 只有共享层准备。
- **反馈**　请勿把原始日志、个人目录、账户或聊天内容发到公开渠道。安全问题遵循安全报告说明。取得同版本源码可使用「版本与更新 → 许可与源码」。

## Before you try the preview

Chat File Finder is an independent Windows x64 project for locating files referenced in local Codex desktop chats. It is not affiliated with or endorsed by OpenAI. The [lightweight EXE](https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v2.8.0-preview.3-lite) requires the [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). There is no hosted update endpoint. [Report vulnerabilities privately](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new).

- Run `ChatFileFinder.exe` from a new local folder. Windows may warn or block the unsigned EXE. Verify the source and checksums without disabling security protections. The SHA256SUMS.txt file lets you compare the file contents with the published checksum.
- The new application has separate settings and an independent update channel. Old shortcuts and previous choices do not migrate. Do not apply updates across product channels.
- Enter a filename on the home screen and press Enter for recent files from up to 12 chats in one project. Switch projects in the file center or select **Chat files** for one chat. Check duplicate filenames and paths manually.
- Monitoring is off by default. Supported diagnostic launches may process private text in memory. A model label difference cannot establish server-side routing. Existing sessions are left alone.
- Usage totals cover only loaded records. Manual account and quota checks may go online. An unknown client build can start normally without diagnostics. Real signed-in cold starts, independent Windows profiles, long sessions and physical multi-monitor layouts need further validation. No desktop releases for macOS or Linux yet.
- Use **Updates → License and source** for the matching source. Keep sensitive reports, credentials and raw logs out of public discussions.
