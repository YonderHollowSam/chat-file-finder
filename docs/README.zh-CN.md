<p align="center"><img src="../src/Desktop/Graphite.png" width="58" height="58" alt=""></p>
<h1 align="center">对话文件助手</h1>
<p align="center">从 Codex 对话找文件，拿着文件也能反查对话。　<a href="../README.md">English</a></p>
<p align="center"><a href="https://github.com/YonderHollowSam/chat-file-finder/releases/download/v3.4.0-preview.4-lite/ChatFileFinder.exe"><img src="images/download.svg" width="266" alt="下载 Windows x64 版"></a></p>
<p align="center"><a href="https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v3.4.0-preview.4-lite">3.4.0-preview.4 轻量版 · 未签名</a> · 需要 <a href="https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0">.NET 10 桌面运行时 x64</a></p>

![跨项目搜索、预览、比较版本、按任务打包和查看用量。示例动画。](images/overview-zh.gif)

[**观看 60 秒演示**](https://github.com/YonderHollowSam/chat-file-finder/releases/download/v3.4.0-preview.4-lite/CFF-34-full-zh.mp4) · [更新日志](../CHANGELOG.md#chinese) · [使用说明](USAGE.zh-CN.md) · [隐私](../SECURITY.md)

*演示使用虚构项目，含界面局部、动画及示例数据。*

## 找回文件，先看一眼

![文件名只记得一半？ 快捷搜索](images/1-search-zh.png)

在首页按 **回车** 查当前项目最近 12 段对话，按 **Ctrl+Enter** 查全部项目。需要更早的文件时，可以勾选归档。按「最近修改」排序，避免把最近提到的旧稿当成新稿。

![发出去之前，先翻一遍 文档预览](images/2-preview-zh.png)

选中可信文件按 **空格**。列表会显示图片缩略图，也能预览文本、代码、PDF 和 Office 文档。勾选「本机 Office 转 PDF」后，用「PDF 预览」查看 DOCX、XLSX、PPTX。双击和「打开文件」仍用默认应用。

<details>
<summary>搜索设置与预览限制</summary>

在「快捷搜索」里按 **Ctrl+D** 收藏。可选全局快捷键、最近打开的 50 个路径和加密索引。目录可排除，缓存可清除。没有完整路径时可在项目内找同名文件或文件夹。

普通网页链接在临时副本中停用。PPTX 还提供按幻灯片顺序排列的文字视图。转换需要本机 Office 和 PDF 预览组件，受保护或带外部资源的文档可能无法转换。

</details>

## 找到改动，核对定稿

![这份文件，哪次对话改过？ 来源反查](images/3-trace-zh.png)

把一份文件拖入「来源与版本」，按路径查看文件变动、回复链接和路径提及。选中一条记录，可以继续查看那次对话里的其他文件。文件改名或移动后可能匹配不到。

![改的是哪一行？ 版本比较](images/4-compare-zh.png)

拖入两份文档，或在时间轴中按 Ctrl 多选。比较提取的文字、表格值和公式，或并排看图。定稿标记能发现后续修改，不能恢复已覆盖的版本。

<details>
<summary>文件来源和版本的判断依据</summary>

仅凭路径不能证明是谁创建了文件。来源反查使用未归档的本地记录。

同目录、名称相近的文件会列为候选。文字比较不检查图形和版式。定稿摘要保存在本机。

</details>

## 跟进任务，整理交付

![不用轮流切回三个项目 任务看板](images/5-tasks-zh.png)

按项目看当前轮次、最近活动、已观察时长和 Token 数。看板开着或最小化时，助手收到明确的完成事件才提醒。

![交付文件，自己挑 成果打包](images/6-pack-zh.png)

选择任务，点「读取本轮文件」，再勾选需要的成果。导出 ZIP 时保留文件名，重名自动编号。也能多选后按 **Ctrl+C** 或直接拖出。

<details>
<summary>任务范围与分享注意事项</summary>

看板最多读取最近 80 份会话文件的末尾，每份显示最近 4 轮。没有新事件不代表任务已结束。

打包前可以手动补充文件。ZIP 未加密，包含文件当前的内容和元数据。分享前请自行核对。

</details>

## 查看用量，核对余额

![哪天用的 Token 最多？ 用量趋势](images/7-trends-zh.png)

今天按小时统计，近 7、30、90 天按日统计。可按项目、模型和线程筛选，补扫本机历史。统计可能不完整，不能用于核对账单。

![额度回升前，还剩多少？ 余额变化](images/8-quota-zh.png)

「重置记录」显示倒计时及到期前最后一次采样。「余额变化」对比回升前后两次读数，支持筛选提前回升和此前已用完的记录。两次采样之间的真实余额未知。

<details>
<summary>模型标识、查询时段和样本保留</summary>

模型监测默认关闭。开启后可固定会话，在悬浮窗查看用量和模型标识。标识不同不能单独证明发生了改道。

重置提醒和联网查询可分别开启。可选固定间隔、临近重置或自定义跨午夜时段。查询样本可选加密保留 7、30 或 90 天，也可以手动清除。

</details>

## 安装与隐私

查文件和看用量都不需要重启 Codex。索引默认在内存中，定时联网、查询留存和模型监测默认关闭。诊断流可能包含对话和代码。[使用前须知](PREVIEW.md)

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
