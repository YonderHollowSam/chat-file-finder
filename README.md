# <img src="src/Desktop/Graphite.png" width="38" height="38" alt=""> 对话文件助手 · Chat File Finder

**从对话里找回本地文件，即使你只记得文件名。**

这款独立 Windows 工具支持检索 Codex 桌面版保存的会话，还能按项目查看 Token 并比较可见的模型标识。

Windows x64 · [MPL-2.0](LICENSE) · 2.8.0-preview.1 · [English](README.en.md) · [预览版限制](docs/PREVIEW.md) · [快速开始](docs/START.md) · [隐私说明](SECURITY.md)

> **源码预览版** · [下载 v2.8.0-preview.1 源码](https://github.com/YonderHollowSam/chat-file-finder/archive/refs/tags/v2.8.0-preview.1.zip) · [私密报告漏洞](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new)
>
> 本次不提供预编译 EXE。请在 Windows x64 上使用 .NET 10 SDK 和 PowerShell 7.2+ 构建。首次启动默认关闭模型监测。

![约 17 秒的合成演示。搜索月报，选择 Final 目录中的 PDF，筛选 Atlas 的 Token 用量，再查看 Orion 的模型标识差异。](docs/images/tour.gif)

**17 秒演示**　以上均为示例数据。也可以分步查看 [文件定位](docs/images/files.png) · [用量分布](docs/images/usage.png) · [调用时间轴](docs/images/evidence.png)。

## 第一次用，先找一份文件

1. 解压源码，打开源码目录，在 PowerShell 中执行 `./scripts/build.ps1`。测试通过后双击 `artifacts/release/2.8.0-preview.1/win-x64/ChatFileFinder.exe`。[查看启动界面](docs/images/launcher.png)
2. 在首页输入关键词，按回车查 **最近交付**，范围是同一项目最近 12 个会话。需要指定项目和对话时点 **从对话选文件**，可带着关键词继续筛选。
3. 两份文件都叫 `月报.pdf` 时，先核对 `Final` 和 `Draft` 目录，再双击目标文件。已知完整路径时，直接粘贴到 **文件直开**，点 **打开所在目录** 即可在资源管理器中定位。

找文件和看用量都无需重启 Codex。首次使用默认关闭模型监测，已保存的选择会保留。点 **EN** 切换语言。

## 并行做项目时

| 想知道什么 | 在哪里看 |
| --- | --- |
| Atlas 今天用了多少 Token？ | 打开 **用量分析**，选 **今日**，按项目分组。搜索 Atlas 即可单独汇总。 |
| 还剩多少额度？ | 用量页显示账户最近一次额度快照和时间。点 **刷新额度** 才通过原版客户端主动查询。缺少的窗口会显示“未提供”。 |
| 能否只看一个线程？ | 在 **查看监测** 中手选线程，再点 **迷你**。置顶小窗会保留选择。 |
| 请求和响应的名称一致吗？ | 监测窗口运行时，在 **调用时间轴** 勾选 **仅显示差异**，横向滚动可看正文、事件模型头和来源。 |

**用量范围**　默认统计近期会话文件中已读取的记录，按响应 ID 去重。缓存属于输入，推理属于输出。可手动补扫近 7 天。数据可能不完整，不能用来核算账单。

**模型标识的边界**　演示中 Orion 请求 `model-A`，响应和事件头显示 `model-B`。这只说明可见标识有差异。助手无法验证后台模型权重，也无法直接读取原始 WebSocket 握手头。没有可靠响应 ID 的头会单独列出。

## 隐私与启动

- 文件和用量记录在本机处理。助手不配置解密代理，不安装根证书，不替换官方核心。
- 诊断流可能包含对话和代码。需要诊断时，等已有任务结束并正常退出原版桌面应用，再开启 **模型监测**，通过助手手动启动。助手不会接管已运行的任务。开始前请阅读[隐私与安全边界](SECURITY.md)。
- 本工具由独立开发者维护，未获 OpenAI 官方背书。本地构建的 EXE 尚无 Windows Authenticode 发布签名。本版未绑定公网地址，默认检查本地签名目录。带固定 HTTPS 源的构建需先授权联网，自动检查只读清单。下载和安装需确认且客户端空闲。[兼容、更新与回退](docs/UPDATES.md)

## 从源码运行

在 Windows x64 上准备 PowerShell 7.2+ 和 .NET 10 SDK。从仓库根目录执行以下命令。首次构建需还原运行时依赖。

```powershell
./scripts/build.ps1
```

测试通过后，程序和校验单位于 `artifacts/release/2.8.0-preview.1/win-x64/`。打包版也可从 **版本与更新 → 许可与源码** 离线导出对应源码。当前仅提供 Windows 桌面版。macOS 和 Linux 处于[共享核心验证阶段](docs/ARCHITECTURE.md)。

[使用说明](docs/USAGE.zh-CN.md) · [测试记录](docs/VALIDATION.md) · [构建与核验](docs/RELEASE.md) · [许可与依赖](docs/LICENSING.md) · [路线图](docs/ROADMAP.md) · [参与开发](CONTRIBUTING.md) · [宣传素材](docs/MEDIA.md)
