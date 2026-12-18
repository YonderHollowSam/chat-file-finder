# 私密漏洞反馈准备 / Private reporting setup

**已启用。** 仓库管理员设置已通过 GitHub API 回读确认。[私密报告入口](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new)。非管理员视角及通知投递仍待单独验证。

## 准备顺序

1. 获得授权后先准备空的公开仓库。不要提前公开项目文件、上传 Release 或开放普通 Issue。GitHub 的私密漏洞报告功能适用于已启用该功能的公开仓库。[GitHub 设置说明](https://docs.github.com/en/code-security/how-tos/report-and-fix-vulnerabilities/configure-vulnerability-reporting/configure-for-a-repository)
2. 仓库管理员在安全设置中启用 Private vulnerability reporting。也可以通过已认证的 GitHub CLI 使用下方脚本。脚本不会创建仓库、推送代码或自动提交报告。不要把令牌写在命令行或项目文件里。
3. 用另一名非管理员的受信任测试者核实 Security 页的 Report a vulnerability 按钮。由维护者明确允许后，仅用虚构、不含任何漏洞细节的内容核对私密可见范围与通知。公开 Issue 列表中不得出现该报告。测试结束后按平台流程关闭测试记录。
4. 确认维护者能接收通知，再把真实入口和验证日期更新到 SECURITY.md、预览说明及 Issue 引导。若开通失败，保留未启用提示。不要在公开 Issue 中接收漏洞细节。

## 维护工具

默认不联网。以下两条命令只显示操作计划。

```powershell
./scripts/private-reporting.ps1
./scripts/private-reporting.ps1 -Repository OWNER/REPO -Enable -WhatIf
```

获得独立授权后，替换 OWNER/REPO。用 -Check 只读取状态。用 -Enable 会先检查目标仓库和当前状态，经确认后请求启用，再读取状态复核。未开启或核验失败时返回错误。脚本只针对明确给出的仓库，不能验证举报人的实际界面及通知投递。[GitHub 仓库 API](https://docs.github.com/en/rest/repos/repos#enable-private-vulnerability-reporting-for-a-repository)

## First commit privacy

先运行 `./scripts/check-first-commit.ps1`。它不会提交、暂存、联网或输出身份。脚本拒绝未确认的普通邮箱，检查作者和提交者两种身份。若需保护个人邮箱，从 GitHub 账号的邮件设置取得该账号实际的 noreply 地址，只在项目仓库配置。不要填虚构地址。显示名称、签名证书和账号归属仍需单独复核。首次暂存后运行 `./scripts/check-first-commit.ps1 -RequireStaged`，再次逐项检查索引差异。

## English

Private reporting is enabled for this repository. [Report privately](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new). Only the setting has been verified. Reporter access and delivery still need independent confirmation. Never post sensitive details in a public issue.
