# NxFileViewer Fork v4

[![Viewer downloads](https://img.shields.io/endpoint?url=https%3A%2F%2Fnxfile.sandmaennchen5.de%2Fdownloads.json&style=flat-square)](.github/Download-badge.md)

![Release](https://img.shields.io/github/v/release/sandmaennchen5/fork_NxFileViewer?label=release&style=flat-square)
![Prerelease](https://img.shields.io/github/v/release/sandmaennchen5/fork_NxFileViewer?include_prereleases&label=prerelease&style=flat-square)
![OS](https://img.shields.io/badge/OS-Windows%20%7C%20Linux%20%7C%20macOS-success?style=flat-square)
![Architecture](https://img.shields.io/badge/Architecture-x86%20%7C%20x64%20%7C%20arm64-blue?style=flat-square)

[![.NET](https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fraw.githubusercontent.com%2Fsandmaennchen5%2Ffork_NxFileViewer%2Fmaster%2Fsrc%2Fglobal.json&query=%24.sdk.version&logo=dotnet&label=.&color=512BD4&style=flat-square)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
![Avalonia](https://img.shields.io/badge/dynamic/xml?url=https%3A%2F%2Fraw.githubusercontent.com%2Fsandmaennchen5%2Ffork_NxFileViewer%2Frefs%2Fheads%2Fmaster%2Fsrc%2FDirectory.Build.props&query=%2FProject%2FPropertyGroup%2FAvaloniaVersion&label=Avalonia&color=512BD4&style=flat-square)
![Application](https://img.shields.io/badge/Application-Desktop-orange?style=flat-square)

Browse, verify and manage Nintendo Switch packages on Windows, Linux and macOS with a desktop application based on [LibHac](https://github.com/Thealexbarney/LibHac).

**[Download](https://github.com/sandmaennchen5/fork_NxFileViewer/releases)** · **[Documentation](docs/README.md)** · **[Screenshots](docs/Screenshots.md)** · **[Changelog](CHANGELOG.md)** · **[Discord](https://discord.gg/tjvhd3jw3d)**

## Upcoming download changes

We plan to publish both package types during the transition so the updater can move existing installations over safely.

- **Linux and macOS:** We plan to phase out standalone binary ZIPs in favor of the Linux **AppImage** and the macOS **.app** available as a DMG or app ZIP. The native packages are easier to launch. When you install an update and a matching native package is available, the updater installs it beside the old binary and uses the same dedicated data folder. It keeps a backup of the old binary and restarts it if the new app fails to open.
- **.NET:** We plan to phase out `without-net` downloads. With Avalonia, the extra download size for bundled .NET is modest enough to make it the default. The current x64 Viewer ZIPs add about 32 MB in the measured builds. Bundling lets users open the app without installing a matching runtime. The updater prefers your existing .NET variant and automatically chooses the bundled package when the selected release has no compatible `without-net` package.
- **Windows:** We plan to phase out **x86** downloads and focus on **x64** and **ARM64**. On x64 Windows, the updater prefers a compatible x64 package when updating an x86 installation. It asks for confirmation before switching and prefers bundled .NET so the switch can run without a separate x64 runtime installation. On 32-bit Windows, the last x86 release remains the final compatible version.

Install a transition release with the updated updater before the older package variants are retired. If the newest release lacks a compatible package, the updater can offer the newest earlier compatible release above your installed version. [How application updates work](docs/Application-updates.md)

## Get started

Open **Assets** on the [release page](https://github.com/sandmaennchen5/fork_NxFileViewer/releases) and choose a Viewer package for your operating system and processor. If the stable release has no package for your platform, check the prereleases.

| Operating system | Choose and launch |
| --- | --- |
| **Windows** | Choose `win-x64` for most Intel or AMD PCs, `win-arm64` for Windows on ARM, or `win-x86` for older 32-bit Windows if offered. Extract the ZIP to a writable folder and run `NxFileViewerFork.exe`. |
| **Linux** | Choose `linux-x64` or `linux-arm64`. Download the AppImage or extract it from the AppImage ZIP, mark it executable and launch it. If you choose a standalone binary ZIP, extract it and start `NxFileViewerFork`. |
| **macOS** | Choose `osx-arm64` for Apple Silicon or `osx-x64` for Intel. Copy the `.app` from the DMG or extract it from the app ZIP, then open it in Finder. `~/Applications` is one possible destination. |

Choose **`with-net`** for the bundled runtime.
For **`without-net`**, install the matching .NET 10 runtime for your platform and architecture.
Use **.NET Desktop Runtime** on Windows and **.NET Runtime** on Linux or macOS.

Once the Viewer opens, configure your keys under **Settings → Keys** as needed. Open a file or drop files and folders into **Batch**. The Windows Explorer menu and offline firmware hash references are optional downloads.

See the [installation guide](docs/Installation.md) for detailed steps, AppImage permissions and data locations. For browser access from a Docker container, see the [Docker setup guide](docker/README.md).

## Features

| Feature | Capabilities |
| --- | --- |
| [File browser](docs/User-guide.md#file-check) | NSP, NSZ, XCI, XCZ, NCA and Super packages; content tree, metadata, images and exports |
| [Integrity checks](docs/User-guide.md#file-check) | NCA hashes and signatures, missing contents/keys, package structure and security information |
| [NUP (experimental)](docs/User-guide.md#nup-files) | Base game, update and DLC metadata, ExeFS/RomFS browsing and SHA-256 verification in File and Batch |
| [Batch processing](docs/User-guide.md#batch-check) | Multiple files/folders, selected-file actions, filtering, sorting, saved history and CSV/Excel export |
| [Renaming](docs/Renaming.md) | Independent game/update/DLC/Super/multi-package presets, custom variables, simulation and target folders |
| [Compression](docs/NSZ-plugin.md) | NSP ↔ NSZ and XCI ↔ XCZ using nicoboss/nsz or nscb_rust, with source/output verification |
| [Package tools](docs/PACKAGE_ENGINES.md) | Convert, merge and split NSP/XCI using nscb_rust or Kronos; merge order game → update → DLC |
| [Homebrew and SD](docs/SD-and-MTP.md) | NRO metadata, read-only NAX0, FAT32 split NCAs and emuMMC content discovery |
| [Sphaira MTP](docs/SD-and-MTP.md) | Import Switch files and folders into a local cache on Windows, Linux and macOS. Experimental direct reading on Windows. |
| [NAND](docs/NAND-plugin.md) | Read-only analysis and partition export from dumps and accessible physical drives on Windows, Linux and macOS |
| [Archives](docs/User-guide.md#archives-and-firmware) | ZIP/7z, nested archives, game packages and firmware folders |
| [Firmware](docs/Firmware-verification.md) | Identify and verify firmware sets; online references and optional offline hashes |
| [Explorer integration](docs/Explorer-integration.md) | Classic/Windows 11 menus, file associations and multi-file open, verify and package actions |
| [Key management](docs/User-guide.md#keys-and-title-sources) | prod.keys/title.keys discovery, validation, custom paths and missing-key diagnostics |
| [Title sources](docs/Title-providers.md) | Configurable title-name providers and title websites |
| [Updates](docs/Application-updates.md) | Application/plugin update checks, architecture/runtime matching and verified downloads |
| [Diagnostics](docs/Logging.md) | Live logs, retained sessions and a separate [LogViewer](docs/LogViewer.md) |
| Interface | English, French, German and Spanish; light/dark/system themes; shared workspace with retained results |

Detailed workflows, configuration and limitations are in the **[documentation](docs/README.md)**.

## Plugin availability

The table lists the architectures supported by NxFileViewer’s managed plugin installer. An emulated plugin requires the corresponding Windows x64 compatibility support. TitleDB and firmware hashes are data downloads available on all three platforms.

| Plugin | Windows | Linux | macOS |
| --- | --- | --- | --- |
| [NxNandManager](docs/NAND-plugin.md) | x86, x64, ARM64 | — | — |
| [nicoboss/nsz CLI](docs/NSZ-plugin.md) | x64, ARM64 | x64, ARM64 | — |
| [NXPress](docs/NSZ-plugin.md) | x64, ARM64 (x64 binary) | x64, ARM64 | Intel, Apple silicon |
| [nscb_rust](docs/PACKAGE_ENGINES.md) | x64, ARM64 (x64 binary) | x64 | — |
| [NSCB Desktop](docs/PACKAGE_ENGINES.md) | x64, ARM64 (x64 binary) | x64 | — |
| [Kronos / NSC_BUILDER](docs/PACKAGE_ENGINES.md) | x64, ARM64 (x64 Python) | — | — |
| [Modern Explorer context menu](docs/Explorer-integration.md) | Windows 11 x64, ARM64 | — | — |

These are the installer targets configured in [external-sources.json](src/config/external-sources.json). Actual downloads also depend on the upstream release.

## 🧭 Roadmap
### ✅ Done
- NAND File Explorer (like in Nx Game Info)
- Windows Explorer - Context Menu
- update .NET 10 (November 10, 2026 End of support .NET 8)
- Special sorting alphabetical by game (Base+Patch+DLC)
- Avalonia UI
- compress tools NSZ + ncsb_rust
### ⏳ In Progress
- Linux and MacOS
- MTP (Sphaira) support
- SuperNSP / SuperXCI Split and Merge tools NSC_Builder + nscb_rust
- Automatic tool switching in case of failure
- NUP File Support
### 🔜 Planned
### 💭 Brainstorm / Ideas
- Plugin nxdumphost (Dump content from switch via pc host and directly into batch)

## Screenshots

![Start](screenshots/Start.png)

![Batch game overview](screenshots/Batch-Game-Overview.png)

[All screenshots](docs/Screenshots.md)

## Feedback and community

Report bugs or feature requests, find your Support ID and participate in polls under **Info**. See [feedback, polls and system reports](docs/Community.md) for public/private log choices, reminders, optional reporting and companion-service requirements.

## Development and credits

Build with the **.NET 10 SDK** on Windows; see [build, tests and publishing](docs/Development.md).
Default settings and naming presets are editable under [src/config](src/config/README.md).

Based on [Myster-Tee/NxFileViewer](https://github.com/Myster-Tee/NxFileViewer) and [LibHac](https://github.com/Thealexbarney/LibHac).
See [credits](CREDITS.txt), [license](LICENSE) and [third-party notices](docs/THIRD-PARTY-NOTICES.txt).
