# 本地构建和发布检查

## 首次提交复查

阅读[预览说明](PREVIEW.md)和[私密报告准备](PRIVATE-REPORTING.md)。运行 `./scripts/check-first-commit.ps1`。仅在明确允许暂存后使用 -RequireStaged 复查索引。检查脚本按需手动执行，不改 Git 配置，也没有安装全局钩子。没有公开仓库时不要宣称已开通私密报告。

## 构建环境

使用 Windows x64、.NET 10 SDK 和 PowerShell 7.2 或更高版本。测试涉及 WPF，需可用的 Windows 图形会话。默认断言使用隔离目录和模拟数据，构建只读取微软公开依赖。源码不包含官方客户端。

在源码库根目录运行以下命令。

```powershell
./scripts/check-source.ps1
./scripts/build.ps1
```

第二条命令检查准确的源文件清单，生成内嵌源码、运行断言，再构建 Windows 自包含程序并实测离线源码导出。单文件 EXE 及 SHA256SUMS.txt 在版本目录下，版本化源码 ZIP 在 artifacts/release 内。只跑测试使用 `./scripts/build.ps1 -TestOnly`。可用以下命令核对生成文件与校验单。

```powershell
$version = ([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
$folder = "artifacts/release/$version/win-x64"
$exe = Join-Path $folder 'ChatFileFinder.exe'
$expected = ((Get-Content (Join-Path $folder SHA256SUMS.txt) -Raw) -split ' ')[0]
if ((Get-FileHash -LiteralPath $exe).Hash -ne $expected) { throw 'Checksum mismatch' }
```

校验和可比对文件是否变化，无法替代可信签名。脚本不会安装程序、覆盖日常入口或更改快捷方式。

## 本地评审包

1. 用 PowerShell 7 运行 `./scripts/render-icon.ps1 -Destination <已存在的临时目录>` 可重新绘制 10 个尺寸的 ICO 和 PNG。确认外观后再替换源码素材。日常回归样本由 tests/DocsDemos.cs 生成，首页演示图与动图由 tests/Media 离屏渲染。[素材和复核步骤](MEDIA.md)列出独立生成命令，发布用图须单独审查后加入图片摘要清单。
2. 完成构建后，在持有本地预览密钥的维护机运行 `./scripts/package-local.ps1 -KeyName $LocalSigningKey`。只打包指定文件，读取实际构建的依赖元数据，并将运行时许可和第三方声明收入便携 ZIP。生成的便携、升级及源码 ZIP 均位于 artifacts/release 内。前两者同时包含 LICENSE、许可说明、对应源码包和第三方声明。源码文件变更后必须重新构建。
3. 在具有匹配版本源码、独立 EXE 和三个 ZIP 的目录中运行 `./scripts/package-local.ps1 -VerifyOnly`。无需私钥。验证器用源码中固定的公钥核对 SHA256SUMS.txt 的 ECDSA 签名，再核对三个 ZIP 的 SHA-256、两个程序包中的 EXE、LICENSE、说明与内含源码包。务必独立核实公钥来源。此签名只用于本地评审，EXE 没有 Windows 发布签名。

## 发行包最终核验

在可信源码和预览密钥环境中完成打包后，执行 `./scripts/accept-release.ps1`。该脚本只核验文件。它先验证三个 ZIP 的签名校验单，再检查每个源文件、压缩包的预期路径与重复项、程序版本与摘要、第三方声明、MPL 原文、兼容性记录和两份更新清单。更新清单的序号须高于同期便携包。过期清单须重新签发。

首次运行还要分别从独立 EXE 与便携包的解压副本执行 `--installed` 界面验收。使用全新临时配置，不预填监测开关。测试并发启动和首次运行时，按刚创建的进程 ID 查找窗口。不可将此测试指向在用程序。活跃工作期间不要更换运行中的 EXE。最终报告在 artifacts/release 下按版本号单独保存。

## 对应源码验证

源码 ZIP 可在新目录解压，无需 Git 历史。按 README 的构建要求运行 `./scripts/build.ps1`。源码包内的 scripts/source-files.txt 是明确审核的入包清单，不能直接用整个工作目录代替。新增文件先核对用途、大小和隐私，再更新清单。正常发行构建将已检查的源码作为内嵌资源，生成同版本源码 ZIP。直接使用 dotnet 进行调试时不嵌入源码。

程序支持 `--export-source`，在工作目录生成同版本源码 ZIP。成功返回 0，目标已存在或写入失败返回 1。此入口不启动 WPF、Codex 或诊断进程。源码获取方式和第三方许可范围见[许可说明](LICENSING.md)。

## HTTPS 更新模拟验证

运行常规测试时会临时监听 127.0.0.1 的随机端口，证书与连接设置限于测试进程，不改系统信任库。模拟时钟提前触发 6 小时期限，验证调度、同意与撤销、仅取清单、请求字段、证书、签名、防回退、下载异常及中途取消。

签署本地程序包后，可用下列命令测试完整文件传输。旧版程序只作为临时副本，测试运行器使用旧版版本号执行当前更新代码，验证本地读取与 HTTPS 下载、失败恢复和新进程启动。该测试不替换实际使用目录，不为真实任务关闭其他应用。测试目录位于 artifacts/update-test。

```powershell
./scripts/test-update.ps1 -PreviousExe './artifacts/release/PREVIOUS-VERSION/win-x64/ChatFileFinder.exe'
```

## 可选的本机验证

仅在已有官方商店包的 Windows 测试环境中执行。关闭同一候选目录里的旧测试窗口。直接运行 `tests/bin/Release/net10.0-windows/win-x64/Tests.exe --installed "$exe"` 会使用临时空账户和独立目录检查界面、手动启动门控及托盘操作。不在共享工作会话中强制关闭任何进程。

`tests/stock_parallel.py` 是可选的双项目端到端测试驱动。它需要另行提供已审核、符合脚本内摘要的测试夹具 stock_check.py、Python 3.11、websockets 16、本机已验证的商店核心和刚构建的发布包。外部夹具未随源码再分发，默认构建和 CI 不依赖它。命令格式如下，参数需替换成可信的本地文件。

```powershell
python -I -B tests/stock_parallel.py <fixture-path> <official-core-path> ws --no-id
python -I -B tests/stock_parallel.py <fixture-path> <official-core-path> sse
```

## 共享核心与跨平台检查

构建脚本先执行 tests/Portable 的跨平台断言，再运行 Windows 测试。其他平台的开发者可按[架构文档](ARCHITECTURE.md)单独执行共享层测试。目标依赖解析和平台实机结果须分别报告。新宿主不得在共享层加入系统证书、账户或平台专用应用程序接口。

## 可选性能和稳定性检查

从源码目录使用以下命令，两个模式均使用独立临时目录和本地合成记录。

```powershell
dotnet run --project tests -c Release -- --benchmark
dotnet run --project tests -c Release -- --soak 120
```

前者输出时间分位数、当前线程单次分配和托管堆增量。后者启动八路本地写入，检查分段、重复、逆序、重连和最终汇总，参数为 5 至 600 秒。结果只代表本机测试场景。

## 可选本机只读抽查

默认测试不会读取当前用户会话。授权使用本机记录后，可单独运行 `tests/bin/Release/net10.0-windows/win-x64/Tests.exe --local-summary`。它读取默认来源，输出聚合计数和窗口是否存在。此命令不用于 CI、截图或公开测试夹具。可见行数会随近期文件尾部移动。

## 发布门槛

- [x] 确认项目许可为 MPL-2.0，提供离线对应源码和第三方许可文件。
- [ ] 正式发布前复核名称、图标和第三方条款。准备私密漏洞反馈渠道。
- [ ] 检查完整 Git 历史、待提交内容和图片。运行 `./scripts/check-source.ps1 -Snapshot` 并人工解压检查。该脚本扫描非忽略的当前文件，不能验证历史或识别所有敏感信息。
- [ ] 在第二个 Windows 账户或独立干净系统中实测未安装商店包、未登录、未知版本、取消、并发及退出路径。临时用户目录和注入的测试状态只作补充。
- [ ] 空闲时通过候选版全新启动官方桌面应用，用正常工作核实双项目、切换和恢复普通启动。分别记录模拟和真实结果，不额外制造付费请求。
- [x] 完成双语入门说明、匿名演示、版本说明和本地评审签名校验单。
- [ ] 确认公开发行所用的更新公钥、轮换与恢复方案并重新验签。首版可保留未做 Authenticode 签名的状态，须明确提示用户并提供核验说明。
- [ ] 在获得明确发布授权后再创建远程仓库、推送源码或上传 Release。CI 配置仅做测试和构建，不自动发布。

## 本机回退

预览程序与稳定程序分开存放。若预览版异常，等任务结束后退出预览版，从原来的快捷方式重新启动稳定版；若内置核心版本不兼容，则使用官方快捷方式普通打开。不要修改安装文件，不要绕过校验。
