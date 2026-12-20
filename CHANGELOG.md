# Chat File Finder · 更新日志

[English](#english) · [简体中文](#chinese) · [Windows x64 Lite](https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v3.4.0-preview.4-lite)

<a id="english"></a>

## 3.4.0-preview.4 Lite

This release combines six development milestones since [2.8.0-preview.3 Lite](https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v2.8.0-preview.3-lite). The milestone numbers below describe the work included in this download.

### 3.4 · Usage trends and Office PDF preview

- Review hourly usage today or daily totals for 7, 30 or 90 days. Filter by project, model or thread. The chart leaves gaps where records are missing.
- **Reset history** shows the last available sample before a scheduled reset. **Balance changes** compares adjacent samples from the same source and quota period, including increases before the expected reset. An increase can also reflect an account switch or correction. The exact reset time and balance between samples remain unknown.
- Choose a daily time range, including overnight, and an interval of 2–1,440 minutes. Online checks require confirmation each time you enable them. Save successful query samples locally with Windows user encryption for 7, 30 or 90 days, or clear them manually. Saving is off by default.
- Added a quota-only compatibility check for Codex desktop 26.1215.5372.0. Diagnostic launch has a separate compatibility check.
- **Local Office PDF** uses installed Microsoft Office to convert trusted DOCX, XLSX and PPTX files in the background. Select **View PDF** or press **Space** on a selected file. **Open**, double-click and Enter keep your default app.
- The preview fixes in this build allow a separate Word or Excel instance when another process exists. Ordinary HTTP and HTTPS hyperlinks are disabled in a temporary copy while preserving their displayed text and formatting. Linked images, external templates and unsupported active content can still block conversion. When conversion fails, the helper displays a reason.

### 3.3 · Tasks and delivery ZIPs

- Review recent turns across projects, filter active work and get a completion notification while the board is open. A quiet thread has no recent events. Only an explicit completion event triggers an alert.
- Choose **Load turn files**, check the current file paths and select items to export. ZIPs contain filenames without local directory paths. Duplicate names get numbered. ZIPs are unencrypted and file metadata is preserved.
- Optional alerts use the latest quota sample. Scheduled checks can run at fixed intervals or more often near a known reset.

### 3.2 · Find the source and compare copies

- Drop a file into **File history** to find changes, reply links and path mentions in local chats. A path match alone cannot establish who created a file.
- Review likely versions in the same folder or select two files yourself. Compare bytes, extracted text or images side by side. Mark a file as final and check whether it changed later. The marker stores a digest, so it cannot restore overwritten content.
- Added a slide text view for PPTX when the native preview is unavailable, and a countdown for known quota windows.

### 3.1 · Preview and move between apps

- Preview Office files and PDFs with supported local Microsoft preview handlers. Browse image thumbnails and use Space to inspect a file.
- Select multiple items with Ctrl or Shift. Use Ctrl+C to copy files or drag them to a compatible app. Dragging offers a copy operation only.

### 3.0 · Quick search

- Open search from the tray or choose an optional system shortcut. Pin favorites with Ctrl+D and optionally remember up to 50 recently opened paths.
- Reuse unchanged chat logs between scans. The index stays in memory by default. Enable encrypted storage, exclude folders or clear the index in **Settings**.

### 2.9 · Search coverage

- Press Ctrl+Enter on the home screen to search across projects. Archived chats require a separate opt-in.
- Fixed missed results in longer chats, forked sessions and result sets larger than 300. Project searches now include folders. Sort by last mention or actual modification time.

[Preview limits and setup](docs/PREVIEW.md) · [Privacy](SECURITY.md) · [Compare source changes](https://github.com/YonderHollowSam/chat-file-finder/compare/v2.8.0-preview.3-lite...v3.4.0-preview.4-lite)

<a id="chinese"></a>

## 3.4.0-preview.4 轻量版

本次发布汇总了自 [2.8.0-preview.3 轻量版](https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v2.8.0-preview.3-lite) 以来的六个开发阶段。下面列出的功能都包含在本次下载中。

### 3.4 · 用量趋势与 Office 转 PDF

- 今天按小时统计，近 7、30、90 天按日统计。支持按项目、模型或线程筛选，没有记录的时段保留空缺。
- 「重置记录」展示计划重置前最后一次采样。「余额变化」对比同来源、同周期的相邻采样，显示回升前已用、剩余以及回升后的余额。切换账户或数据修正也可能造成回升，无法由此认定发生了赠送重置，也无法精确还原两次采样间的余额。
- 支持自定义查询时段、跨午夜和 2 至 1440 分钟间隔。每次启用定时联网都需要确认。成功的查询样本可选择加密保留 7、30 或 90 天，也可手动清除，默认不落盘。
- 增加对 Codex 桌面版 26.1215.5372.0 的额度查询兼容校验。模型诊断启动仍单独核验。
- 勾选「本机 Office 转 PDF」后，选择可信的 DOCX、XLSX、PPTX，点击「PDF 预览」或在列表按空格。助手调用本机 Microsoft Office 后台转换。「打开文件」、双击和回车仍交给系统默认应用。
- 修复后台 Word 或 Excel 进程导致的误拦截。普通网页链接会在临时副本中停用，保留显示文字和格式。外链图片、外部模板及不支持的活动内容仍会受到限制。失败时显示原因。

### 3.3 · 多项目看板与成果打包

- 按项目查看近期轮次、活动状态及已读 Token。看板打开期间，只在收到明确的完成事件后提醒。
- 点「读取本轮文件」后，核对并勾选当前文件再导出 ZIP。压缩包不含原目录路径，重名文件自动编号。ZIP 未加密，原文件的内部元数据仍会保留。
- 可按最近的额度快照设置重置前提醒，或选择固定频率和临近重置查询。

### 3.2 · 来源反查与版本比较

- 将文件拖入「来源与版本」，区分文件变动、回复链接和路径提及。匹配到路径不能单独证明文件由该轮创建。
- 按修改时间查看同目录候选版本，也可手动指定两份文件。支持比较文件字节、提取文字差异或并排看图。定稿标记记录内容摘要，可检查后续变更，无法恢复已覆盖的旧内容。
- 新增 PPTX 幻灯片文字视图和已知额度周期的重置倒计时。

### 3.1 · 快速预览与多选

- 使用本机支持的 Microsoft 预览组件查看 Office 和 PDF，列表中按需显示图片缩略图。
- Ctrl 或 Shift 多选，Ctrl+C 复制文件，也可拖出到其他应用。拖拽只提供复制操作。

### 3.0 · 快捷搜索

- 从托盘或可选全局热键呼出搜索框。Ctrl+D 收藏，可选记录最近打开的 50 个路径。
- 增量索引复用未变化的会话，默认只留在内存中。可开启加密保存、排除目录和清除索引。

### 2.9 · 扩大搜索范围

- 首页按 Ctrl+Enter 跨项目搜索本机会话，归档记录单独勾选。
- 修复长对话、分支会话和 300 条之后的结果漏检。项目搜索支持文件夹，最近提及和最近修改可分别排序。

[详细使用说明](docs/USAGE.zh-CN.md) · [预览版限制](docs/PREVIEW.md) · [安全与隐私](SECURITY.md)
