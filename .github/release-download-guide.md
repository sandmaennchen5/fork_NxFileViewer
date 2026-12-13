#### Which ZIP file do I need?

Choose the ZIP for your operating system (`win`, `linux` and `osx`)
and an available `{Arch}` such as `x64`, `arm64` or `x86`.

Packages ending `{Variant}` in `with-net` include .NET. Packages ending in `without-net` require a matching .NET runtime.
Check the release assets for the variants published with this release.

- Windows: `NxFileViewerFork_v{{ViewerVersion}}_win-{Arch}-{Variant}.zip`. Unzip and launch it.
- Linux: `NxFileViewerFork_v{{ViewerVersion}}_linux-{Arch}-{Variant}.AppImage.zip`. Unzip, mark the AppImage executable and launch it.
- macOS: `NxFileViewerFork_v{{ViewerVersion}}_osx-{Arch}-{Variant}.dmg` or `NxFileViewerFork_v{{ViewerVersion}}_osx-{Arch}-{Variant}.app.zip`. Copy the app from the DMG or extract the ZIP, then open the `.app`.

##### Optional: modern Windows 11 Explorer context menu

The modern context menu can also be installed through the program settings. Use these setup ZIPs for offline installation and choose the Windows architecture (x64 or ARM64). They do not contain the viewer itself.

- `NxFileViewerFork.Explorer_{{ExplorerVersion}}_win-{Arch}.zip` — {Arch}: x64, arm64.

##### Optional: offline firmware hash references

Extract beside the viewer for offline firmware verification. These ZIPs contain hash references, not firmware files or the viewer.

- `NxFileViewerFork.FirmwareHashes_v{{ViewerVersion}}.zip`

##### Docker

Docker images are published separately to GHCR. See the [Docker setup guide](https://github.com/sandmaennchen5/fork_NxFileViewer/tree/master/docker) for image tags and container setup.

##### Update metadata and compatibility packages

- `nxfileviewer-update.json` lists packages for current and compatible older updaters.
- `nxfileviewer-packages.json` is the package index with SHA-256 checksums for the updater.
- `NxFileViewer_v{{ViewerVersion}}_{Arch}.zip` and corresponding `_self-contained` variants, when published, support the Windows transition updater. Older `NxFileViewerFork_v…` and `NxFileViewerFork_Avalonia_v…` ZIP layouts may also appear for compatibility.
- GitHub generates the **Source code** archives for building from source. For normal installations, use the platform packages above.
