# 对话文件助手 / Chat File Finder · Windows x64

请先阅读 PREVIEW.md。首次使用默认关闭模型监测，新名称下的设置独立保存。文件和用量功能可独立使用。

公开预览版仅提供源码。请先在 Windows x64 上使用 PowerShell 7.2+ 和 .NET 10 SDK 从源码根目录执行 `./scripts/build.ps1`。项目采用 MPL-2.0。点「版本与更新 → 许可与源码 → 导出本版源码」即可离线获取，也可打开随包的 source.zip（文件名包含版本号）。许可全文见 LICENSE。

构建后在 artifacts/release 的对应版本目录中双击 **ChatFileFinder.exe**。无需覆盖旧版。关闭主窗口会收起到托盘，点「退出」结束助手。

- **找文件**　首页输入关键词后按回车查最近交付，或点「从对话选文件」查指定对话。重名时核对完整目录。点击「打开所在目录」可直接定位已填入的路径。
- **看用量**　点「用量分析」。无需开启模型监测。默认只看本机已读记录，手动刷新额度会通过官方进程联网查询。
- **看模型标识**　需要诊断时，等原任务结束后用助手全新启动原版应用。响应标识不足以证明后台模型权重。敏感任务可关闭监测。
- **核对程序**　用 PowerShell 运行 `Get-FileHash -LiteralPath '.\ChatFileFinder.exe'`，与 SHA256SUMS.txt 对照。EXE 未做 Authenticode 发布签名。请从可信来源获取校验值。

本版未配置公开更新源。进入「版本与更新」查看本地清单及自动检查时间。安装前需确认，忙时不会替换程序。

## English

This preview has no public update server. Check the source and next check time in **Updates**. Install only when idle.

Read PREVIEW.md first. Monitoring defaults to off. This application uses a separate settings directory. The desktop package is for Windows x64 only.

Licensed under MPL-2.0. Select **Updates → License and source → Export source ZIP** or use the bundled versioned source archive. See LICENSE for the full text.

This release provides source only. Use PowerShell 7.2+ and .NET 10 SDK on Windows x64. From the source directory, run `./scripts/build.ps1`. Run **ChatFileFinder.exe** from the matching version folder under artifacts/release. Closing the launcher minimizes it to the tray. Choose **Exit** to quit.

- **Chat files** finds local files in a selected project and chat. Check the folder when filenames match. **Open folder** selects the file in Explorer.
- **Usage analytics** works with monitoring off. Local history is partial. **Refresh limits** makes an explicit account query using the verified official client.
- **Monitor** can compare model labels when launched with the supported diagnostic connection. Wait for active tasks to finish before a fresh launch. Labels cannot prove which weights ran.
- The EXE has no Authenticode release signature. Compare its SHA-256 with a trusted copy of the checksum. See LICENSING.md and notices for distribution status and third-party terms.
