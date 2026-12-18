# Chat File Finder · 宣传素材 / Media kit

[简体中文首页](../README.md) · [English README](../README.en.md) · [许可范围](LICENSING.md)

下列画面使用虚构项目 Atlas、Orion 和 Vega。GIF 来自程序的离屏界面控件，演示操作由脚本驱动。横版和竖版是宣传插图。没有使用真实会话、账号截图或线上推理记录。

## 素材索引 / Assets

| 用途 | 尺寸 | 简体中文 | English |
| --- | --- | --- | --- |
| 首页循环演示 / Tour | 1104 × 710 | [17.22 秒](images/tour.gif) | [17.44 seconds](images/tour-en.gif) |
| 仓库分享封面 / Social preview | 1280 × 640 | [横图](images/social.png) | [Landscape](images/social-en.png) |
| 社区长图 / Community poster | 1080 × 1440 | [竖图](images/poster.png) | [Portrait](images/poster-en.png) |
| 文件定位 / File search | 1104 × 710 | [静态图](images/files.png) | [Still](images/files-en.png) |
| 用量分布 / Token usage | 1104 × 710 | [静态图](images/usage.png) | [Still](images/usage-en.png) |
| 模型标识 / Model labels | 1104 × 710 | [静态图](images/evidence.png) | [Still](images/evidence-en.png) |
| 启动器 / Launcher | 574 × 802 | [静态图](images/launcher.png) | [Still](images/launcher-en.png) |

![两份同名月报分属不同目录的宣传示意图](images/social.png)

## 仓库简介草稿

对话文件助手是一款独立的 Windows 工具。它支持从 Codex 对话定位本地文件，按项目查看 Token 用量，核对请求和响应中的模型标识。支持中文和英文。

An independent Windows companion for Codex. Find files from chats, review token usage by project and compare requested and reported model labels.

**Topics 建议**　`codex` · `windows` · `developer-tools` · `file-search` · `token-usage` · `wpf` · `dotnet`

## 中文社区文案草稿

**同名的两份月报，定稿存在哪个文件夹了？**

我做了一个 Windows 小工具「对话文件助手」。它可以从本地保存的 Codex 会话里找文件。打开「从对话选文件」，选项目、搜文件名，就可以核对目录、定位文件。忘了是哪次对话，还能看同一项目最近 12 个会话的交付记录。

平时做多个项目，我也会按项目查 Token。文件和用量功能可以单独用。模型监测需要主动开启，它展示请求与响应里可见的标识，不能单凭差异认定后台改道。

图里是演示数据。欢迎告诉我，你最常遇到的是文件重名、路径失效，还是记不清文件在哪次对话里？反馈时请隐去私人路径、账户信息及对话内容。

## English post draft

**Which folder contains the final Report.pdf?**

I built Chat File Finder for Windows to find local files mentioned in Codex chats. Pick a project, search for a filename and compare the folders before opening a file. If you forget which chat it came from, check the latest 12 chats in that project.

You can also review token usage by project. File search and usage work with monitoring off. The optional timeline compares visible model labels. A mismatch alone cannot prove a reroute.

The demo uses synthetic data. Which slows you down most, duplicate filenames, moved files or finding the right chat? Please leave private paths, account details and chat content out of feedback.

## 使用与复核

- 仓库和社区文案均为本地草稿。平台范围为 Windows x64。请保留图上的演示标注及独立项目说明。使用前核对实际版本和许可，发布地址确定后再补链接。
- 在 Windows x64 的源码目录运行 `dotnet run --project tests/Tests.csproj -c Release -- --render-media`，输出位于 `artifacts/showcase/`。检查文件名、界面和路径，再更新 docs/images 中选定的图片。文件、用量、时间轴静态图分别来自 found、totals、timeline 帧。其他演示帧留在本地。
- GIF 逐帧解码检查原始像素与停留时间。图片和动图按摘要逐一审核。不同系统字体或渲染设置可能改变摘要，不要盲目替换审核值。
- 用 PowerShell 7.2+ 执行 `./scripts/preview-media.ps1`，离线生成双语首页预览和素材包。该脚本不会启动客户端、联网加载素材或执行发布。
