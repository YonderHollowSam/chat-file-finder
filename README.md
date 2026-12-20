<p align="center"><img src="src/Desktop/Graphite.png" width="58" height="58" alt=""></p>
<h1 align="center">Chat File Finder</h1>
<p align="center">Find a file from a Codex chat, or find the chat from a file.　<a href="docs/README.zh-CN.md">简体中文</a></p>
<p align="center"><a href="https://github.com/YonderHollowSam/chat-file-finder/releases/download/v3.4.0-preview.4-lite/ChatFileFinder.exe"><img src="docs/images/download-en.svg" width="266" alt="Download for Windows x64"></a></p>
<p align="center"><a href="https://github.com/YonderHollowSam/chat-file-finder/releases/tag/v3.4.0-preview.4-lite">3.4.0-preview.4 Lite · Unsigned</a> · Requires <a href="https://dotnet.microsoft.com/en-us/download/dotnet/10.0">.NET 10 Desktop Runtime x64</a></p>

![Search chats, preview files, compare drafts, export a ZIP and review usage. Illustrated demo.](docs/images/overview-en.gif)

[**Watch the 60-second tour**](https://github.com/YonderHollowSam/chat-file-finder/releases/download/v3.4.0-preview.4-lite/CFF-34-full-en.mp4) · [Changelog](CHANGELOG.md#english) · [Getting started](docs/PREVIEW.md) · [Privacy](SECURITY.md)

*Illustrated demo with sample files, app details and simulated usage.*

## Find and preview

![Remember half a filename? Quick search](docs/images/1-search-en.png)

Press **Enter** for the last 12 chats in one project or **Ctrl+Enter** for all projects. Include archived chats when needed. Sort by **Last modified** if an old draft came up in a newer chat.

![Check the layout before you send Preview](docs/images/2-preview-en.png)

Press **Space** on a trusted file. Browse image thumbnails, text, code, PDFs and Office documents. With Microsoft Office installed, try **Local Office PDF** for DOCX, XLSX and PPTX. **Open** and double-click still use your default app.

<details>
<summary>Search settings and preview limits</summary>

Use **Ctrl+D** for favorites in Quick search. Set a global shortcut, opt into the last 50 opened paths or save an encrypted index. Exclude folders and clear the cache in Settings. Search a project for a moved file or folder.

Ordinary web links are disabled in a temporary copy. PPTX also has a slide text view. Conversion requires local Office and a PDF preview handler. Protected documents or external resources can block it.

</details>

## Trace and compare

![Which chat changed this file? Find source](docs/images/3-trace-en.png)

Drop one file into **File history** to see recorded changes, reply links and mentions of the same path. Select a match to see other files from that chat. A moved or renamed file may be missed.

![What changed between drafts? Versions](docs/images/4-compare-en.png)

Drop in two files or Ctrl-select likely versions. Compare extracted text, cell values and formulas, or put two images side by side. A final marker can reveal a later edit. It cannot recover an overwritten copy.

<details>
<summary>How file history works</summary>

File history uses non-archived local records. A path match alone cannot prove who created a file.

Nearby files with similar names are candidates. Text comparison omits graphics and formatting. Final markers use a local digest.

</details>

## Follow tasks and collect files

![Three projects in one view Tasks](docs/images/5-tasks-en.png)

Filter tasks by project to see the last event, observed time and tokens. Keep the board open or minimized to get an alert when a completion event arrives.

![Choose what goes in the ZIP Export ZIP](docs/images/6-pack-en.png)

Choose **Load turn files** and check the items to include. Duplicate names get numbered in the ZIP. You can also select multiple files and press **Ctrl+C** or drag them out together.

<details>
<summary>Task coverage and ZIP privacy</summary>

The board reads the tails of up to 80 recent session files and shows up to four turns from each. A quiet turn may still be running.

Add files manually when needed. ZIPs are unencrypted and contain current file contents and metadata. Review the selection before sharing.

</details>

## Review usage and quota

![Where did the tokens go? Usage trends](docs/images/7-trends-en.png)

Explore today by hour or the last 7, 30 or 90 days by day. Scan earlier local records and filter by project, model or thread. Local totals may be incomplete and should not be used for billing.

![How much quota was left? Balance changes](docs/images/8-quota-en.png)

See the countdown and the last sample before a scheduled reset. **Balance changes** compares consecutive readings. Filter for early increases or a previously exhausted balance. Exact usage between samples is unknown.

<details>
<summary>Model labels, online checks and storage</summary>

Optional model monitoring lets you pin a session and see model labels and tokens in a floating window. A label difference alone cannot confirm rerouting.

Enable alerts separately from online checks. Choose fixed intervals, near-reset checks or custom overnight hours. Optionally encrypt query history for 7, 30 or 90 days, or clear it manually.

</details>

## Setup and privacy

You can search and review usage without restarting Codex. The index starts in memory. Scheduled online checks, saved quota samples and model monitoring are off by default. Diagnostics may contain chats and code. [Read the preview notes](docs/PREVIEW.md)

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
