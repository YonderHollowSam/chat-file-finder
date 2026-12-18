# <img src="src/Desktop/Graphite.png" width="36" height="36" alt=""> Chat File Finder

Find local files in your Codex chats and open their folders in File Explorer. [简体中文](docs/README.zh-CN.md)

[![Download for Windows x64](docs/images/download-en.svg)](https://github.com/YonderHollowSam/chat-file-finder/releases/download/v2.8.0-preview.1-lite/ChatFileFinder.exe)

[Unsigned preview](https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v2.8.0-preview.1-lite) · [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)

<details>
<summary>Verify the download</summary>

Install the Windows x64 Desktop Runtime if needed. In the download folder, run this in PowerShell.

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath .\ChatFileFinder.exe).Hash
```

The SHA-256 should match this value, ignoring case. If it differs, do not run the file.

`59dff2982b5b46475ec12bfe91e1d8b53cc02f4dfa5ac2446000845c92014207`

</details>

![Sample search for Report.pdf in Draft and Final, followed by usage and model labels](docs/images/tour-en.gif)

*Sample data.*

## Find a file

Type part of the filename and press **Enter** to search the project's 12 most recent chats. If two results are named `Report.pdf`, compare their folders before opening one.

Choose **Chat files** to search a specific conversation. If a file has moved, look for the same name in the project. The app cannot restore deleted files.

## Privacy

File search runs locally. You can leave Codex open. You can also check token usage by project. Local totals may be incomplete.

Model monitoring is off by default. Diagnostics can include chats and code. A change in model labels alone doesn't prove rerouting. [Privacy and security](SECURITY.md)

## Build from source

Run `./scripts/build.ps1` from the repository root on Windows x64 with PowerShell 7.2+ and the .NET 10 SDK. This build bundles the runtime, so its checksum differs from the lightweight release. [Source for the lightweight EXE](https://github.com/YonderHollowSam/chat-file-finder/tree/v2.8.0-preview.1-lite)

Export the matching source from **Updates → License and source**.

[Report a bug](https://github.com/YonderHollowSam/chat-file-finder/issues/new/choose) · [Report a vulnerability privately](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new) · [MPL-2.0](LICENSE)

Independent project. No affiliation with OpenAI.
