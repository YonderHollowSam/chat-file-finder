# 许可与分发 / Licensing and distribution

## 项目许可

自 2.5.0-preview.2 起，Chat File Finder 在本源码包内提供的项目代码按 Mozilla Public License 2.0（MPL-2.0）授权。完整英文条款在源码根目录的 LICENSE 中，也可查看 [Mozilla 官方原文](https://www.mozilla.org/en-US/MPL/2.0/)。以下摘要不改变许可条款。

- 适用范围包括 src、tests、scripts 中的项目代码、构建配置、项目自有文档及随源码提供的项目资源。源文件使用 SPDX-License-Identifier 标注。不能直接加入注释的清单、图标和示例图片由本说明标明许可范围。
- 允许商用和修改。向外分发覆盖文件的修改版时，须依 MPL-2.0 向接收者提供相应源码，保留适用的许可和权利声明。只在自己或组织内部使用修改版，通常无需向公众发布。独立新文件如果不含受 MPL 覆盖的代码，可以采用其他许可。[Mozilla 常见问题第 5 至 11 项](https://www.mozilla.org/en-US/MPL/2.0/FAQ/)
- 发布修改后的 EXE 时，须告知接收者如何及时、合理地获得相应版本的受覆盖源码。只能收取不超过分发成本的源码获取费用。无需把修改提交到原作者的仓库。[MPL 第 3 节](https://www.mozilla.org/en-US/MPL/2.0/#responsibilities)

## 如何离线取得本版源码

在已打包程序中打开「版本与更新 → 许可与源码 → 导出本版源码」。也可直接解压同版本的 chat-file-finder-版本号-source.zip。运行 `./scripts/build.ps1` 后可在 `artifacts/release/` 找到此文件。源码包中包含 LICENSE、构建脚本和 README.md。命令行运行程序并传入 --export-source 可将版本化 ZIP 写到当前目录，已有同名文件时不会覆盖。

## 名称、图标与组件

公开候选使用独立名称对话文件助手 / Chat File Finder。Codex 仅用于说明兼容性或标识被操作的客户端。几何图标及其生成脚本随项目源码提供。代码和素材许可不授予商标权，也不表示 OpenAI 为本项目背书。再分发时请清楚标示来源，避免让使用者误认官方版本。名称仅做了公开检索初筛，未做正式商标清查。[MPL 第 2.3 节](https://www.mozilla.org/en-US/MPL/2.0/) · [OpenAI 品牌指引](https://openai.com/brand/)

Microsoft .NET 运行时和第三方组件依其各自条款提供。GitHub Releases 的 Windows x64 轻量版由系统安装的 .NET 10 桌面运行时提供支持。EXE 内含应用启动宿主，对应的 MIT 许可及第三方声明在导出源码包的 `notices/Microsoft.NETCore.App.Host.win-x64/10.0.16/` 下。轻量版不附带完整运行时、原版 Codex 或用户会话。[.NET 许可说明](https://github.com/dotnet/core/blob/main/license-information.md) · [Windows 组件说明](https://github.com/dotnet/core/blob/main/license-information-windows.md)

## Windows 自包含包

候选构建使用 .NET 10。项目的 MPL-2.0 不替代微软或其他权利人的条款。原生组件可能作为单文件宿主的一部分分发。

- .NET 单文件运行时、coreclr、DiaSymReader Native、PresentationNative、vcruntime140 和 wpfgfx 适用[微软 .NET Library 条款](https://dotnet.microsoft.com/en-us/dotnet_library_license.htm)。
- D3DCompiler_47_cor3.dll 需要另查 [Windows SDK 条款](https://learn.microsoft.com/en-us/legal/windows-sdk/license) 的可分发代码要求。
- 对外分发自包含二进制前，须落实适用的传递条款、分销和终端用户条件及其他义务。附上许可文件和链接不能替代这些步骤。若尚未完成，优先只评审项目源码，不公开分发预览 EXE。

## English

Starting with 2.5.0-preview.2, the project’s own code, build files, tests, scripts, documentation and bundled project assets are provided under the Mozilla Public License 2.0. This notice also covers files that cannot contain inline notices. See LICENSE in the source root or the [official text](https://www.mozilla.org/en-US/MPL/2.0/).

To obtain the corresponding source offline, open **Updates → License and source → Export source ZIP**, or run the packaged application with `--export-source` from a writable folder. The build script writes the matching ZIP to `artifacts/release/`. Follow README.en.md to rebuild.

When distributing a modified executable, make the covered source, including modifications, available under MPL-2.0 and inform recipients how to obtain it. Retain applicable notices. The license does not grant trademark rights or imply endorsement. Third-party components retain their own licenses. The lightweight Windows x64 EXE uses the installed .NET 10 Desktop Runtime. Its offline source export includes the MIT license and third-party notices for the application host under `notices/Microsoft.NETCore.App.Host.win-x64/10.0.16/`. The [.NET Library license](https://dotnet.microsoft.com/en-us/dotnet_library_license.htm) and [Windows SDK terms](https://learn.microsoft.com/en-us/legal/windows-sdk/license) apply to specific binaries. Confirm distribution obligations before redistributing the self-contained package. The official Codex application and external test fixtures are not included.
