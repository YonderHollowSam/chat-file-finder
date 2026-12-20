<p align="center"><img src="../src/Desktop/Graphite.png" width="58" height="58" alt=""></p>
<h1 align="center">对话文件助手</h1>
<p align="center">从 Codex 对话里找文件，直接打开或查看所在目录。　<a href="../README.md">English</a></p>
<p align="center"><a href="https://github.com/YonderHollowSam/chat-file-finder/releases/download/v3.4.0-preview.4-lite/ChatFileFinder.exe"><img src="images/download.svg" width="266" alt="下载 Windows x64 版"></a></p>
<p align="center"><a href="https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v3.4.0-preview.4-lite">3.4.0-preview.4 轻量版 · 未签名</a> · 需要 <a href="https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0">.NET 10 桌面运行时 x64</a></p>

**[从 2.8 到 3.4 的更新](../CHANGELOG.md#chinese)** · 跨项目找文件、反查来源对话、比较版本，还能按任务打包成果。

![搜索月报，核对 Draft 和 Final 目录，在资源管理器中定位并打开定稿。](images/tour.gif)

[观看 32 秒演示（MP4）](https://github.com/YonderHollowSam/chat-file-finder/releases/download/v2.8.0-preview.1-lite/Chat-File-Finder-zh.mp4) · [查看静态图](images/find-zh.png) · 示例动画

![选中支持的图片或文本，按空格预览。点击「在文件夹中查看」定位原件。](images/preview-zh.png)

![按项目查看 Token 总量和占比，关闭模型监测也能使用。](images/usage-zh.png)

![在调用时间轴对照请求和响应的模型标识。仅凭标识差异不能确认改道。](images/labels-zh.png)

![在悬浮窗中固定一个会话，查看模型标识和 Token 用量。](images/float-zh.png)

*以上演示和配图来自早期版本，使用示例数据。圆环根据表中用量绘制。*

## 使用说明

在首页输入文件名，按 **回车** 查当前项目最近 12 次对话，按 **Ctrl+Enter** 跨项目查本地历史。想找最新修改的版本，选择「最近修改」。

| 想做什么 | 操作 |
|---|---|
| 找到提及文件的对话 | 打开「来源与版本」，拖入一份文件 |
| 比较两份草稿 | 打开「来源与版本」，拖入两份文件 |
| 预览文档 | 在列表中选中文件按空格。装有 Microsoft Office 时可勾选「本机 Office 转 PDF」预览 DOCX、XLSX、PPTX |
| 按任务整理成果 | 「任务看板」→「读取本轮文件」→ 勾选 →「打包所选」 |
| 查看 Token 用量和余额回升 | 「用量分析」→「用量趋势」或「余额变化」 |

「打开文件」和双击仍使用默认应用。只预览可信的文件。[完整使用说明](USAGE.zh-CN.md) · [预览版限制](PREVIEW.md)

**文件移走了怎么办？** 在项目内查找同名文件，核对路径后再打开。已删除的文件无法恢复。[文件查找指南](USAGE.zh-CN.md#文件中心)

**需要重启 Codex 吗？** 查文件和看用量都不需要。用量只统计读到的本地记录，不能用来核对账单。

**会读取哪些内容？** 文件查找在本机读取会话记录。模型监测默认关闭，开启后诊断信息可能包含对话和代码。[隐私与安全](../SECURITY.md)

<details>
<summary>安装与校验</summary>

Windows x64 用户如果缺少运行时，请在[微软下载页](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)选择 **.NET 桌面运行时 10 → Windows → x64**。校验通过后双击 ChatFileFinder.exe 即可。

在下载目录打开 PowerShell，运行以下命令。

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath .\ChatFileFinder.exe).Hash
```

对照下面校验文件中的 SHA-256，字母大小写可忽略。结果不同请勿运行。

[SHA256SUMS.txt](https://github.com/YonderHollowSam/chat-file-finder/releases/download/v3.4.0-preview.4-lite/SHA256SUMS.txt)

</details>

## 从源码运行

在 Windows x64 上安装 PowerShell 7.2+ 和 .NET 10 SDK，从仓库根目录运行 `./scripts/build.ps1`。本地构建包含运行时，校验值与轻量版不同。[轻量版对应源码](https://github.com/YonderHollowSam/chat-file-finder/tree/v3.4.0-preview.4-lite)

打开 **版本与更新 → 许可与源码** 可导出对应版本的源码。

[反馈问题](https://github.com/YonderHollowSam/chat-file-finder/issues/new/choose) · [私密报告漏洞](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new) · [MPL-2.0](../LICENSE)

本项目由独立开发者维护，与 OpenAI 无隶属关系。
