# <img src="../src/Desktop/Graphite.png" width="36" height="36" alt=""> 对话文件助手

从 Codex 对话里找文件，直接打开或查看所在目录。[English](../README.md)

[![下载 Windows x64 版](images/download.svg)](https://github.com/YonderHollowSam/chat-file-finder/releases/download/v2.8.0-preview.1-lite/ChatFileFinder.exe)

[未签名预览版](https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v2.8.0-preview.1-lite) · 需要 [.NET 10 桌面运行时 x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)

<details>
<summary>校验下载文件</summary>

在下载目录打开 PowerShell，运行以下命令。

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath .\ChatFileFinder.exe).Hash
```

对照下面的 SHA-256，字母大小写可忽略。结果不同请勿运行。

`59dff2982b5b46475ec12bfe91e1d8b53cc02f4dfa5ac2446000845c92014207`

</details>

![演示如何从 Draft 和 Final 中找到月报，再查看用量和模型标识](images/tour.gif)

*图中为示例数据。*

## 找文件

输入部分文件名，按回车搜索当前项目最近 12 次对话。遇到同名文件，先核对目录再打开。

要查某次对话，点 **从对话选文件**。文件移走了，可以在项目里查找同名文件。助手无法恢复已删除的文件。[使用说明](USAGE.zh-CN.md)

## 隐私

文件搜索在本机完成，无需重启 Codex。也可以按项目查看 Token 用量，统计范围限于读到的本地记录。

模型监测默认关闭。开启后，诊断信息可能包含对话和代码。仅凭模型名称不同，无法判断请求是否改道。[隐私与安全](../SECURITY.md)

## 从源码运行

在 Windows x64 上安装 PowerShell 7.2+ 和 .NET 10 SDK，从仓库根目录运行 `./scripts/build.ps1`。本地构建包含运行时，校验值与轻量版不同。[轻量版对应源码](https://github.com/YonderHollowSam/chat-file-finder/tree/v2.8.0-preview.1-lite)

打开 **版本与更新 → 许可与源码** 可导出对应版本的源码。

[反馈问题](https://github.com/YonderHollowSam/chat-file-finder/issues/new/choose) · [私密报告漏洞](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new) · [MPL-2.0](../LICENSE)

本项目由独立开发者维护，与 OpenAI 无隶属关系。
