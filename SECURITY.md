# 安全问题与隐私 / Security and privacy

**[通过 GitHub 私密报告安全漏洞](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new)**。请勿在公开 Issue、评论或拉取请求中披露漏洞。若无法使用私密入口，请勿把敏感细节改发到公开渠道。

登录 GitHub 后，在本项目的 **Security → Report a vulnerability** 页面确认入口存在，再通过私密表单提交。提供受影响版本、平台、影响范围、使用虚构文件的最小复现步骤，以及可选的修复建议。不要附上令牌、真实对话、原始诊断、完整 ID、个人路径或未脱敏的截图。

**[Report a vulnerability privately](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new).** Sign in to GitHub and use **Security → Report a vulnerability** on the correct repository. If the button is absent, do not post sensitive information publicly. Supply version, platform, impact and minimal steps using synthetic data. Do not include tokens, raw logs, chats, real paths or unredacted screenshots.

[GitHub 私密报告指引](https://docs.github.com/en/code-security/how-tos/report-and-fix-vulnerabilities/report-privately)

## 预览版的默认行为

新用户和设置文件无效时，助手首页的模型监测默认关闭。已有用户保留明确保存的选择。单独打开用量页面不会创建模型诊断进程。手动执行 --watch-only 会单独开启监测视图。常规启动不会自动发起推理。

诊断导出只保留已识别的来源、模型头字段、事件类型和必要的时间信息。项目路径、对话正文及完整标识不写入诊断文件。每次导出分别生成随机密钥，对线程、轮次、响应 ID 和不在公开命名规则内的模型别名生成短代号。相同别名在单份文件内可以对照。常见模型名和精确时间仍能关联到实际活动，分享前应自行核对。界面上的原始本地信息不适合直接截图公开。

文件入口检查驱动器、路径和父目录，拒绝网络共享、备用数据流及目录联接等路径。若项目位于联接、符号链接或部分云占位目录下，可能无法打开或查找。明示选择的 WSL 来源只用于相应读取功能。路径检查不能替代系统权限，避免使用其他人可以同时修改的目录。

## 选择运行模式

| 模式 | 会访问什么 | 如何停止 |
|---|---|---|
| 额度留存 | 可选保存时间、周期、使用百分比和重置时间。当前用户加密，不隔离同一 Windows 用户下的进程或多个 Codex 账户 | 余额变化中清除；关闭留存；到期自动清理 |
| 本机 Office PDF | 默认关闭。仅对可信文档使用，转换会启动本地 Office 并暂存未加密的 PDF，处理普通网页链接时还会生成临时文档副本。组件可能产生自身缓存 | 关闭预览，检查临时文件清理情况 |
| 任务看板 | 本机读取任务状态与文件引用。通知仅含数量。ZIP 不加密，内容和内部元数据原样保留 | 关闭看板或取消通知，分享前核对文件 |
| 重置提醒与定时查询 | 手动勾选后系统通知可显示采样时间和额度。定时查询需另行启用，通过官方客户端联网读取当前账户额度 | 关闭提醒，查询选仅手动，或关闭用量窗口 |
| 来源与版本 | 按需读取未归档会话及相邻版本，比较结果仅显示在本机窗口。主动定稿时加密保存路径和摘要，不复制文件内容。定稿信息可在重新打开时复核 | 关闭窗口，或单选清除定稿标记 |
| 快捷搜索 | 默认内存索引。可选加密落盘，手动收藏和可选的最近记录包含本地路径，按 Windows 用户保护 | 搜索设置中可清除索引与最近记录，收藏可单独移除 |
| 文件直开 | 指定的本地文件、手动请求的剪贴板内容；从对话选文件时读取本机会话索引和选中记录 | 关闭文件窗口，或退出助手 |
| 检查账户 | 由官方后台完成账户读取，不要求用户粘贴凭据，不主动刷新登录 | 取消检查，助手仅停止自己创建的检查进程 |
| 独立用量分析 | 仅读取本机会话文件中的线程、项目、请求模型、单次用量与额度元数据，无需开启模型监测 | 关闭独立用量窗口 |
| 手动刷新额度 | 只在默认 Windows 源调用官方账户额度查询，可能联网，用户可选择加密留存样本 | 关闭用量窗口取消独立查询 |
| 历史补扫 | 读取近期会话，内存中保留统计与模型元数据 | 点取消或关闭用量窗口 |
| 文件预览 | 文本及图片缩略图在内存解码。主动预览 Office 或 PDF 时把本地文件交给本机 Microsoft 预览组件，组件权限、临时数据及联网策略由系统管理。只预览可信文件 | 关闭预览 |
| 复制和拖出 | 选定的绝对路径会提供给系统剪贴板或接收应用。复制目录可能包含未展示的内容 | 核对接收方和目录后操作 |
| 被动监测 | 本地会话与 SQLite 诊断库中的必要元数据 | 关闭监测开关或退出助手 |
| 诊断启动 | 原版核心的标准错误流可能含完整对话、工具输入输出及私有路径 | 任务结束后正常退出官方客户端，关闭监测再重新打开 |

诊断启动使用仅对新进程生效的环境设置。子进程可能继承环境。关闭监测窗只会退到托盘；退出助手也不会中断正在运行的官方任务。配套进程会继续排空诊断，直至原版核心结束。其他程序、系统和原版核心如何保留内容不受本工具控制。敏感项目建议提前关闭监测。

程序不设置系统代理，不安装证书，不写入官方安装文件。只读数据源不等于“不涉及隐私”。对话选择器会显示会话名称和文件路径；完整扫描需要读取更长的本地记录。不要在共享屏幕时展示私人项目。

预览会拒绝网络路径、重解析点、隐藏文件和部分凭据类文件名。名称过滤无法识别所有机密内容。只预览来源可信的文件，避免在共享屏幕时显示正文。助手不会把预览内容写入统计、导出或诊断包。关闭窗口并不保证立即清零进程内存。

## 账户检查

只从已注册的商店版路径启动签名通过的账户检查进程。账户检查只需要就绪或未登录等结果，不保存账户回包，不枚举网络适配器。单条协议输入上限为 2 MiB，忽略的通知不会重置等待时间。不能据此保证官方客户端或操作系统完全不记录日志。

## 源码包与隐私

离线导出从本版 EXE 自带的 ZIP 复制，不读取工作区或桌面会话，不发送文件。构建时请审查 scripts/source-files.txt 中列出的每个文件。清单校验和敏感模式扫描有局限性。不要把私钥、登录信息、真实原始诊断或个人项目路径放入代码、截图及文档。

## 报告问题

普通问题可附系统版本、应用版本、可复现步骤和去标识的状态文字。请勿提交账户、邮箱、API 密钥、令牌、完整 ID、原始诊断、会话内容、个人目录、数据库或未经检查的截图。

## 更新信任

当前预览版未配置公网更新服务器。带固定 HTTPS 地址的构建也须用户明确同意才会联网，授权不会自动转移到其他地址。自动检查只读取清单，确认升级才下载文件。更新请求不使用 Cookie、默认用户凭据或活动追踪头。服务器可见 IP、时间和请求路径。测试只使用进程内的临时信任根，不把测试证书加入系统。程序内嵌验证公钥，源码和程序均不包含签名私钥。公钥变更须由维护者单独核查。更新包会在暂存、交接和替换时复核，不从清单接受任意下载地址或启动命令。请使用受信任的本地安装目录。详见[更新与恢复](docs/USAGE.zh-CN.md#管理更新)。

## 搜索范围与保留

最近交付只查看所选项目的最近 12 个会话。「全部历史」会按需读取本地会话，归档另行勾选。快捷搜索的排除规则也适用于普通全历史索引，但不会禁止用户主动查看单次会话、磁盘搜索或含归档的结果。索引文件、用户收藏、定稿标记和查询样本使用当前 Windows 用户加密，同一账户下的程序仍可能读取。关闭保存或清理助手的样本文件不会删除官方日志。

## Privacy at a glance

- The app reads local chat files when you use search, task tracking or analytics. Quick Search caches metadata in memory by default. Saving the index, recent paths and quota samples are separate options. Favorites and final markers are stored when you create them. Windows user encryption does not isolate programs running as the same user.
- A folder exclusion limits indexing. Explicit chat views, archive searches and manual disk searches can still show matching paths. Copying and dragging share paths with the clipboard or destination. Delivery ZIPs are unencrypted. Review their contents and embedded metadata before sharing.
- Use previews only with trusted documents. Local Office conversion creates a temporary unencrypted PDF and may create a temporary document without active web hyperlinks. The app attempts cleanup on close. Office and preview components have their own privacy and network settings.
- Account and quota checks use the official client and can access the network. Scheduled quota checks need opt-in and stop on closing the usage window. Saving samples is off by default. Automatic expiry runs when the usage window opens or crosses a UTC day. Account changes can affect comparisons. Alerts may appear on the lock screen.
- Diagnostics are off by default. The relay can see raw conversation and code in memory. The app filters diagnostics before export, but timestamps and model names may still be identifying. Review reports before sharing.
