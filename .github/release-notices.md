### New data folder layout

The Viewer keeps settings, keys, plugins, logs and update backups in its active data folder. You can use a portable folder beside the app, a folder in your Documents, or the operating system’s per-user application data folder. If several data folders already exist, the Viewer asks which one to use at startup.

Open **Settings → Program → Data folder** to see the active location and move it. The Viewer also detects supported older layouts and offers to migrate them. See the [installation guide](https://github.com/sandmaennchen5/fork_NxFileViewer/blob/master/docs/Installation.md#where-the-viewer-stores-data) for the paths on Windows, Linux and macOS.

### NxFileViewer Fork becomes NXForge

**4.2.1 will be the last release under the NxFileViewer Fork name.** The next release will be named **NXForge** and will start a new version series at **1.0.0**.

The 4.2.1 updater is prepared to recognize NXForge 1.0.0 as its successor, even though its version number is lower. On the first regular launch of NXForge, the active NxFileViewer Fork data folder moves to `NXForge-Data` in the same location, whether beside the app, in Documents, or in your per-user application data folder. If both folders already exist, NXForge asks which folder to use and preserves both unless you choose to remove one.
