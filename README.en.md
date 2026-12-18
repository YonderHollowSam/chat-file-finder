# <img src="src/Desktop/Graphite.png" width="38" height="38" alt=""> Chat File Finder

**Find local files from a chat, even if you only remember the filename.**

This independent Windows utility works with saved Codex desktop chats. It can also group token usage by project and compare visible model labels.

Windows x64 · [MPL-2.0](LICENSE) · 2.8.0-preview.1 · [简体中文](README.md) · [Preview limits](docs/PREVIEW.md) · [Privacy](SECURITY.md)

[![Download EXE for Windows x64](docs/images/download-en.svg)](https://github.com/YonderHollowSam/chat-file-finder/releases/download/v2.8.0-preview.1-lite/ChatFileFinder.exe)

**1.53 MB** · Unsigned preview · [Release notes](https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v2.8.0-preview.1-lite) · [SHA256SUMS.txt](https://github.com/YonderHollowSam/chat-file-finder/releases/download/v2.8.0-preview.1-lite/SHA256SUMS.txt) · [Report a vulnerability privately](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new)

**First launch** · If needed, visit [Microsoft's .NET 10 downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). Under the latest **.NET Desktop Runtime 10.0.x**, install **Windows → x64** once. No SDK or compilation is needed.

**SHA-256** · `59dff2982b5b46475ec12bfe91e1d8b53cc02f4dfa5ac2446000845c92014207`

<details>
<summary>Verify ChatFileFinder.exe before opening</summary>

The preview is unsigned. Keep Windows protections enabled. Open PowerShell in the download folder and run

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath .\ChatFileFinder.exe).Hash
```

Compare all 64 characters with the value above, ignoring letter case. If they differ, do not run the file.

</details>

![A 17-second demo with synthetic data. Search for Report, select the PDF in Final, filter tokens by Atlas and compare model labels for Orion.](docs/images/tour-en.gif)

*This 17-second tour uses sample data.*

## Find a file from a chat

1. Save [ChatFileFinder.exe](https://github.com/YonderHollowSam/chat-file-finder/releases/download/v2.8.0-preview.1-lite/ChatFileFinder.exe) in a new local folder. Double-click it and select **EN** on the [home screen](docs/images/launcher-en.png).
2. Type a filename on the home screen and press Enter to search **Recent files** across up to 12 chats in one project. Choose **Chat files** to select a project and chat with the same filter.
3. When two PDFs are called `Report.pdf`, check the folder before you double-click. The example shows one in `Final` and one in `Draft`. Already have a path? Paste it into **Open files** and select **Open folder** to reveal it in Explorer.

File search and usage analytics work without restarting Codex. Monitoring starts off for new users. Saved preferences are preserved.

## Working across projects

| Question | Where to look |
| --- | --- |
| How many tokens did Atlas use today? | In **Usage analytics**, select **Today** and **By project**, then type Atlas. |
| How much quota is left? | Check the time on the account snapshot. Select **Refresh limits** to query the official client. Missing windows display N/A. |
| Can I follow just one thread? | Select a thread in the monitor and choose **Mini** to keep it pinned in a floating window. |
| Did the model labels match? | With the monitor running, open **Timeline**, select **Changes only** and scroll right to compare the response body, event headers and source. |

**Coverage** · Totals count each response ID once in the local records loaded so far. Cached input and reasoning output are already included. Use **Scan last 7 days** to load more history. Totals can be incomplete and should not be used for billing.

**What the labels mean** · In the demo, Orion requests `model-A` and the response and event header report `model-B`. That difference alone cannot confirm a reroute. The helper cannot verify the underlying model weights or read raw WebSocket handshake headers. Headers without reliable IDs stay unassigned.

## Privacy and startup

- File and usage records are processed locally. The helper leaves the official core, system proxy and root certificate store untouched.
- Diagnostic streams can contain chats and code. Read the [privacy notes](SECURITY.md) first. For diagnostics, let current tasks finish, quit the desktop client normally, enable **Model monitoring** and launch Codex from the helper. Existing tasks are left alone.
- This independent project has no OpenAI endorsement. The locally built EXE has no Windows Authenticode release signature. This preview has no public update endpoint. Builds with a fixed HTTPS source require opt-in. Scheduled checks fetch only signed metadata. Downloading and installing require confirmation and an idle client.

## Build from source

The [source for the lightweight EXE](https://github.com/YonderHollowSam/chat-file-finder/tree/v2.8.0-preview.1-lite) is also embedded in the download. The following command bundles the runtime, producing a larger EXE with a different checksum.

On Windows x64 with PowerShell 7.2+ and the .NET 10 SDK, run the following command from the repository root. The first build restores runtime dependencies.

```powershell
./scripts/build.ps1
```

The tested EXE and checksum are written to `artifacts/release/2.8.0-preview.1/win-x64/`. In a packaged build, **Updates → License and source** exports the matching source offline. Windows is the only desktop target available. The shared .NET 10 library can be tested separately on other platforms.

[Licensing](docs/LICENSING.md) · [Contributing](CONTRIBUTING.md) · [Build status](https://github.com/YonderHollowSam/chat-file-finder/actions)
