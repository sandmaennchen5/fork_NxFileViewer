# Download badge

[The workflow](workflows/update-download-badge.yml) generates fresh Shields JSON every six
hours or on manual dispatch. It publishes the file to the webspace over FTPS without
writing to the repository. The README badge reads its data via Shields from `https://nxforge.sandmaennchen5.de/downloads.json`.

## All-inkl webspace setup

Configure these Actions repository secrets in NxFileViewer, using the same names
as the HBStore workflow:

| Secret | Value |
| --- | --- |
| `FTPS_HOST` | All-inkl FTP hostname from KAS, without a protocol or port |
| `FTPS_USER` | FTP username |
| `FTPS_PASSWORD` | FTP account password |
| `FTPS_SERVER_DIR` | FTP path for the document root of `nxforge.sandmaennchen5.de`, relative to the FTP account root or absolute within its FTP view |

Use the NxFileViewer directory for `FTPS_SERVER_DIR`. The workflow uses explicit
FTPS on port 21, verifies the server certificate, uploads to a temporary file,
renames it to `downloads.json`, and compares the public HTTPS response with the
generated file. Run **Update Download Badge** manually to verify the configuration and publish the badge.

## Counted downloads

The [asset filter](scripts/update_download_badge.py) includes published releases and betas
from GitHub and Forgejo, with and without bundled .NET:

- Versioned Windows viewer ZIPs for x64, x86 and ARM64.
- Versioned Linux viewer ZIPs and AppImage packages, including `.AppImage.zip`.
- Versioned macOS viewer ZIPs, `.app.zip` bundles and DMGs.
- Legacy `NxFileViewer` viewer ZIPs for versions before 4.1.0.

Transition updaters from 4.1.0 onward, LogViewer, Explorer packages, firmware hashes,
manifests, source archives and Actions artifacts are excluded. GitLab is excluded
because its release links API does not expose a download counter.

Each counted GitHub asset has two downloads subtracted to account for the
GitLab and Forgejo syncs. The adjusted count is floored at zero per asset.
Forgejo asset counters are added in full.

## Pagination and failures

Release lists and GitHub asset lists are read across all pages. Forgejo's attachment
endpoint returns its complete list without pagination. HTTP status, JSON shape and
counter values are validated. Requests have timeouts and transient failures receive
bounded retries. If any source fails, the existing badge is preserved and the
workflow fails visibly.

These are download counts, not unique users. Repeated downloads and automatic
application updates count too. Deleted assets can no longer be queried. The first
recalculation may reduce an old total that included auxiliary packages. Badge
caching can delay the displayed value.

## Local tests

From the repository root, without network access:

```powershell
python -B -m unittest discover -s .github/scripts -p test_update_download_badge.py
```
