<p align="center"><img src="src/Desktop/Graphite.png" width="58" height="58" alt=""></p>
<h1 align="center">Chat File Finder</h1>
<p align="center">Find files in your Codex chats and open their folders in File Explorer.　<a href="docs/README.zh-CN.md">简体中文</a></p>
<p align="center"><a href="https://github.com/YonderHollowSam/chat-file-finder/releases/download/v3.4.0-preview.4-lite/ChatFileFinder.exe"><img src="docs/images/download-en.svg" width="266" alt="Download for Windows x64"></a></p>
<p align="center"><a href="https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v3.4.0-preview.4-lite">3.4.0-preview.4 Lite · Unsigned</a> · Requires <a href="https://dotnet.microsoft.com/en-us/download/dotnet/10.0">.NET 10 Desktop Runtime x64</a></p>

**[What’s new since 2.8](CHANGELOG.md#english)** · Search all projects, trace a file to its chat, compare versions and export selected files from a task.

![Find Report.pdf in a saved Codex chat, compare Draft and Final, then open the file from Explorer.](docs/images/tour-en.gif)

[Watch the 32-second demo (MP4)](https://github.com/YonderHollowSam/chat-file-finder/releases/download/v2.8.0-preview.1-lite/Chat-File-Finder-en.mp4) · [Static image](docs/images/find-en.png) · Illustrated example

![Select a supported image or text file and press Space to preview it. Show in folder opens File Explorer.](docs/images/preview-en.png)

![Compare total tokens and share by project. Usage analytics works with model monitoring off.](docs/images/usage-en.png)

![The timeline compares requested and reported model names. A mismatch does not confirm rerouting.](docs/images/labels-en.png)

![Pin a thread in the floating window to keep its model labels and token count visible.](docs/images/float-en.png)

*The demo and images use sample data from an earlier build. The ring illustrates the table values.*

## Find a file

<a name="find-a-file"></a>

Type a filename on the home screen. **Enter** searches the latest 12 chats in one project. **Ctrl+Enter** searches local history across projects. Choose **Last modified** to see the most recently edited copy first.

| Task | Action |
|---|---|
| See which chat mentioned a file | **File history** → drop in one file |
| Compare two drafts | **File history** → drop in both files |
| Preview a document | Select the file and press **Space**. For DOCX, XLSX or PPTX, try **Local Office PDF** with Microsoft Office installed. |
| Collect files from a turn | **Tasks** → **Load turn files** → select files → **Export ZIP** |
| Explore token use or quota changes | **Usage analytics** → **Usage trends** or **Balance changes** |

**Open** and double-click use your default app. Only preview files you trust. [Setup and limitations](docs/PREVIEW.md)

**Moved a file?** Search the project for the same name, then check the path. The app cannot recover deleted files.

**Do I need to restart Codex?** You can search files and review usage while Codex is running. Local totals may be incomplete and should not be used for billing.

**What does it read?** File search reads saved conversations locally. Model monitoring is off by default. Diagnostics can include chats and code. [Privacy and security](SECURITY.md)

<details>
<summary>Install and verify</summary>

If needed, install the [Microsoft .NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). After verification, double-click ChatFileFinder.exe. Choose **EN** on the home screen to switch to English.

In the download folder, run this in PowerShell.

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath .\ChatFileFinder.exe).Hash
```

Compare the result with the checksum file below, ignoring case. If it differs, do not run the file.

[SHA256SUMS.txt](https://github.com/YonderHollowSam/chat-file-finder/releases/download/v3.4.0-preview.4-lite/SHA256SUMS.txt)

</details>

## Build from source

Run `./scripts/build.ps1` from the repository root on Windows x64 with PowerShell 7.2+ and the .NET 10 SDK. This build bundles the runtime, so its checksum differs from the lightweight release. [Source for the lightweight EXE](https://github.com/YonderHollowSam/chat-file-finder/tree/v3.4.0-preview.4-lite)

Export the matching source from **Updates → License and source**.

[Report a bug](https://github.com/YonderHollowSam/chat-file-finder/issues/new/choose) · [Report a vulnerability privately](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new) · [MPL-2.0](LICENSE)

Independent project. No affiliation with OpenAI.
