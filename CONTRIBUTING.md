# 开发约定

涉及安全或隐私的问题请先读 [SECURITY.md](SECURITY.md)。首次提交需要复核 Git 作者和提交者的显示名与邮箱，不要把私人数据写入提交记录。

本地开发从 `ChatFileFinder.sln` 开始。执行 `./scripts/build.ps1 -TestOnly` 运行隔离检查，执行 `./scripts/check-source.ps1` 检查当前目录是否包含敏感或未批准的文件。在 macOS 和 Linux 上可用 .NET 10 SDK 执行 `dotnet run --project tests/Portable/PortableChecks.csproj -c Release` 验证共享代码。

- 新增协议样本只允许使用构造数据。不要提交真实会话、认证文件、令牌、私人项目路径或聊天截图。
- 修改模型判断时，给出字段来源、缺失时的行为、跨线程和乱序测试。不得用猜测填补服务端字段。
- 新增核心兼容记录时，先核对应用来源、数字签名、版本、哈希和隔离验证。禁止仅因为版本号相同就放宽校验。
- 修改打开文件的逻辑时，覆盖中文、空格、重名、凭据目录、不可执行范围和路径错误。不要让界面自动运行回复中的指令。
- 文档同时维护中文与英文入口。截图应取自合成环境，检查图片元数据及画面后再更新检查脚本中的摘要。

## 许可与贡献

本项目以 [MPL-2.0](LICENSE) 提供。提交前请确认有权按此许可提供贡献，不要移除原有许可或署名。引入外部代码、图片或依赖时单独注明来源及许可，并先核实分发条件。请勿提交用户数据或签名私钥。

新建源文件请在开头添加相应注释格式的 `SPDX-License-Identifier: MPL-2.0`。新增、删除或改名后请核查并更新 `scripts/source-files.txt`。构建会将清单内文件打进可由用户离线导出的源码包。不要把本机文件、凭据或私人笔记加入清单。

By contributing, confirm you have the right to submit changes under MPL-2.0. Keep applicable notices and identify third-party materials. Review the source inventory before packaging. For bug reports use synthetic examples only. Use SECURITY.md to report vulnerabilities privately.
