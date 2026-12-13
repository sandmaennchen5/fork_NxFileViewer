#!/bin/sh
set -eu

root=$(CDPATH= cd -- "$(dirname "$0")/../.." && pwd)
if ! command -v pwsh >/dev/null 2>&1; then
    export PATH="$HOME/.local/bin:/opt/homebrew/bin:/usr/local/bin:$PATH"
    if ! command -v pwsh >/dev/null 2>&1; then
        sh "$root/tools/Install-PublishWorkerTools.sh" --local
    fi
fi

pwsh -NoLogo -NoProfile -Command '$PSVersionTable.PSVersion.ToString()'
dirname "$(command -v pwsh)" >> "$GITHUB_PATH"
