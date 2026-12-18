# <img src="src/Desktop/Graphite.png" width="38" height="38" alt=""> Chat File Finder

**Find local files from a chat, even if you only remember the filename.**

This independent Windows utility works with saved Codex desktop chats. It can also group token usage by project and compare visible model labels.

Windows x64 · [MPL-2.0](LICENSE) · 2.8.0-preview.1 · [简体中文](README.md) · [Preview limits](docs/PREVIEW.md) · [Quick start](docs/START.md) · [Privacy](SECURITY.md)

> **Source preview** · [Download v2.8.0-preview.1 source](https://github.com/YonderHollowSam/chat-file-finder/archive/refs/tags/v2.8.0-preview.1.zip) · [Report a vulnerability privately](https://github.com/YonderHollowSam/chat-file-finder/security/advisories/new)
>
> No prebuilt EXE is distributed in this release. Build on Windows x64 with the .NET 10 SDK and PowerShell 7.2+. Monitoring is off on first use.

![A 17-second demo with synthetic data. Search for Report, select the PDF in Final, filter tokens by Atlas and compare model labels for Orion.](docs/images/tour-en.gif)

**17-second tour with sample data** · Still images of [chat files](docs/images/files-en.png), [usage by project](docs/images/usage-en.png) and the [timeline](docs/images/evidence-en.png).

## Find a file from a chat

1. Extract the source. In PowerShell, run `./scripts/build.ps1` from the source root. Open `artifacts/release/2.8.0-preview.1/win-x64/ChatFileFinder.exe` and select **EN** on the [launcher](docs/images/launcher-en.png).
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
- This independent project has no OpenAI endorsement. The locally built EXE has no Windows Authenticode release signature. This preview has no public update endpoint. Builds with a fixed HTTPS source require opt-in. Scheduled checks fetch only signed metadata. Downloading and installing require confirmation and an idle client. [Update and recovery guide](docs/UPDATES.md)

## Build from source

On Windows x64 with PowerShell 7.2+ and the .NET 10 SDK, run the following command from the repository root. The first build restores runtime dependencies.

```powershell
./scripts/build.ps1
```

The tested EXE and checksum are written to `artifacts/release/2.8.0-preview.1/win-x64/`. In a packaged build, **Updates → License and source** exports the matching source offline. Windows is the only desktop target available. The [shared .NET 10 library](docs/ARCHITECTURE.md) can be tested separately on other platforms.

[Validation](docs/VALIDATION.md) · [Build checks](docs/RELEASE.md) · [Licensing](docs/LICENSING.md) · [Roadmap](docs/ROADMAP.md) · [Contributing](CONTRIBUTING.md) · [Media kit](docs/MEDIA.md)
