# Chat File Finder · 3.4.0-preview.4 Lite

[Download / 下载](https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v3.4.0-preview.4-lite) · [Changes / 更新日志](../CHANGELOG.md) · [中文使用说明](USAGE.zh-CN.md) · [Security / 隐私](../SECURITY.md)

## Before you start

- **Windows x64.** Install the [Microsoft .NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) if needed. The EXE is unsigned. Compare its SHA-256 with the checksum in the same release. Keep Windows protections enabled.
- **Upgrading.** Download to a new folder. Wait for active tasks before exiting the old helper and switching shortcuts. Avoid replacing an EXE while a diagnostic relay is running. This preview has no public automatic update feed.
- **Search.** Enter checks the latest 12 chats in one project. Ctrl+Enter searches local Windows chat history. You can opt into archived chats. Check the folder before opening similarly named files. A missing or moved file may not be accessible.
- **Preview.** Open and double-click use the system default. Space previews a selected file. Native document previews depend on local Microsoft handlers. For trusted DOCX, XLSX or PPTX files, enable **Local Office PDF** before previewing. Conversion requires desktop Microsoft Office and a PDF preview handler. Fonts, page breaks and spreadsheet print areas can affect output. Legacy Office files use native preview only.
- **Tasks.** The board checks recent turns in the latest 80 accessible chat files, up to four turns per file and the last 4 MiB of each. Keep the board open or minimized for alerts. Review each item before exporting an unencrypted ZIP. It contains the current copies of the files.
- **Usage.** Choose a date range and scan for earlier records. Totals are limited to available samples. Quota windows can change and local samples can span accounts. Online checks are optional and stop when the usage window closes. Empty periods mean the app lacks data. Avoid using these figures for billing.
- **Monitoring.** File search and usage work without model monitoring. It starts off and requires a supported Codex desktop build and a fresh diagnostic launch. If the build is unknown, use a regular launch. Model labels alone do not establish rerouting or the model weights used.

## Standalone windows

Run one command in PowerShell from the download folder to open the corresponding window without starting Codex.

| Window | Command |
|---|---|
| Quick search | `.\ChatFileFinder.exe --quick-search` |
| File center | `.\ChatFileFinder.exe --file-center` |
| File history | `.\ChatFileFinder.exe --versions` |
| Tasks | `.\ChatFileFinder.exe --tasks` |
| Usage analytics | `.\ChatFileFinder.exe --usage` |

## 试用前请确认

- **安装与升级**　Windows x64 轻量版需要 [.NET 10 桌面运行时 x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)。预览版没有 Windows 发行签名，请核对同一次发布中的 SHA-256，保留系统防护。下载到新目录，待任务结束后退出旧版助手再切换快捷方式。不要覆盖仍在运行的程序。当前没有公网自动更新服务。
- **搜索与预览**　回车搜索当前项目最近 12 个会话。Ctrl+Enter 跨项目查历史，可另选归档。空格在助手内预览，双击和「打开文件」使用系统默认应用。原生预览依赖本机组件。DOCX、XLSX 和 PPTX 可选「本机 Office 转 PDF」，需要已安装的桌面版 Microsoft Office 和 PDF 预览组件。仅处理可信文件，字体、分页和打印区域会影响结果。
- **任务与打包**　看板查看最近 80 份可读会话文件，每份最多取末尾 4 MiB 和最近 4 轮。窗口打开或最小化时可提醒。打包的是当前磁盘内容，ZIP 不加密，请先核对文件。
- **用量与重置**　选择日期范围后点补扫。空缺表示未读到记录，统计不能用于结算。余额回升可能源于切换账户或数据修正。定时查询需要确认，关闭用量窗口即停止。
- **诊断兼容性**　查找文件和查看用量不需要开启模型监测。模型监测默认关闭，须用受支持的桌面核心重新启动诊断。已有任务不会被接管。模型标识不能证明实际权重或发生改道。
- **独立入口**　可在下载目录通过上表命令单独打开快捷搜索、文件中心、来源与版本、任务看板或用量分析。

## Feedback / 反馈

Use synthetic files for [issues](https://github.com/YonderHollowSam/chat-file-finder/issues/new/choose). Do not post raw logs, credentials, private paths or chat screenshots. [Report vulnerabilities privately](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new).

本项目由独立开发者维护，与 OpenAI 无隶属关系。macOS 和 Linux 目前仅测试共享代码，没有桌面发行版。报告问题请使用虚构示例，勿上传个人数据。
