### New data folder layout

The Viewer keeps settings, keys, plugins, logs and update backups in its active data folder. You can use a portable folder beside the app, a folder in your Documents, or the operating system’s per-user application data folder. If several data folders already exist, the Viewer asks which one to use at startup.

Open **Settings → Program → Data folder** to see the active location and move it. The Viewer also detects supported older layouts and offers to migrate them. See the [installation guide](https://github.com/sandmaennchen5/NXForge/blob/master/docs/Installation.md#where-the-viewer-stores-data) for the paths on Windows, Linux and macOS.

### NXForge update transition

NXForge 1.0.1 is published as nxforge-v1.0.1 so NXForge 1.0.0 and the prepared NxFileViewer Fork 4.2.1 updater can find it. The release offers NXForge download names alongside the ZIP names those versions expect. Both names contain the same transition package. After this update, NXForge can read regular version tags and branded packages.

Docker uses the new nxforge-data and nxforge-home volumes. The new volumes start empty. Existing Docker volumes remain available separately.
