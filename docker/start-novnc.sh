#!/usr/bin/env bash
set -euo pipefail

# Keep existing volumes accessible when an older Compose file uses an old mount target.
default_data=/opt/nxforge/NXForge-Data
is_mount() {
    awk -v path="$1" '$5 == path { found = 1 } END { exit !found }' /proc/self/mountinfo
}
if [[ "$NXFORGE_DATA_DIRECTORY" == "$default_data" ]] && ! is_mount "$default_data"; then
    for legacy_data in /opt/nxfileviewer/NXForge-Data /opt/nxfileviewer/NxFileViewerFork-Daten; do
        if is_mount "$legacy_data"; then
            export NXFORGE_DATA_DIRECTORY="$legacy_data"
            break
        fi
    done
fi
export NXFORGE_BOOKMARKS="${NXFORGE_BOOKMARKS:-${NXFV_BOOKMARKS:-/games|Games}}"
export NXFORGE_SCREEN_SIZE="${NXFORGE_SCREEN_SIZE:-${NXFV_SCREEN_SIZE:-1600x900x24}}"

if [[ "$(id -u)" == 0 ]]; then
    PUID="${PUID:-1654}"
    PGID="${PGID:-1654}"
    if ! [[ "$PUID" =~ ^[0-9]+$ && "$PGID" =~ ^[0-9]+$ ]]; then
        echo "PUID and PGID must be numeric." >&2
        exit 1
    fi
    # The session bus resolves the effective UID through the container's account database.
    if ! awk -F: -v id="$PGID" '$3 == id { found = 1 } END { exit !found }' /etc/group; then
        printf 'nxforge-g%s:x:%s:\n' "$PGID" "$PGID" >> /etc/group
    fi
    if ! awk -F: -v id="$PUID" '$3 == id { found = 1 } END { exit !found }' /etc/passwd; then
        printf 'nxforge-u%s:x:%s:%s:NXForge:/home/app:/sbin/nologin\n' "$PUID" "$PUID" "$PGID" >> /etc/passwd
    fi
    chown -R "$PUID:$PGID" "$NXFORGE_DATA_DIRECTORY" /home/app
    exec setpriv --reuid="$PUID" --regid="$PGID" --clear-groups "$0" "$@"
fi

configure_file_chooser_bookmarks() {
    local bookmark_file path label entry
    bookmark_file="$HOME/.config/gtk-3.0/bookmarks"
    mkdir -p "$(dirname "$bookmark_file")"
    touch "$bookmark_file"
    IFS=';' read -ra bookmarks <<< "${NXFORGE_BOOKMARKS:-/games|Games}"
    for entry in "${bookmarks[@]}"; do
        path="${entry%%|*}"
        label="${entry#*|}"
        if [[ "$label" == "$entry" ]]; then label="$(basename "$path")"; fi
        if [[ -d "$path" ]] && ! grep -Fqx "file://$path $label" "$bookmark_file"; then
            printf 'file://%s %s\n' "$path" "$label" >> "$bookmark_file"
        fi
    done
}

configure_file_chooser_bookmarks

children=()
session_bus_dir=
cleanup() {
    if (("${#children[@]}" > 0)); then
        kill "${children[@]}" 2>/dev/null || true
        wait "${children[@]}" 2>/dev/null || true
        children=()
    fi
    if [[ -n "$session_bus_dir" ]]; then
        rmdir "$session_bus_dir" 2>/dev/null || true
        unset DBUS_SESSION_BUS_ADDRESS
        session_bus_dir=
    fi
}
trap cleanup EXIT
trap 'exit 0' TERM INT

if [[ -z "${DBUS_SESSION_BUS_ADDRESS:-}" ]]; then
    session_bus_dir="$(mktemp -d)"
    export DBUS_SESSION_BUS_ADDRESS="unix:path=$session_bus_dir/bus"
    dbus-daemon --session --nofork --address="$DBUS_SESSION_BUS_ADDRESS" &
    bus_pid=$!
    children+=("$bus_pid")
    for ((attempt = 0; attempt < 100; attempt++)); do
        if [[ -S "$session_bus_dir/bus" ]]; then break; fi
        if ! kill -0 "$bus_pid" 2>/dev/null; then break; fi
        sleep 0.1
    done
    if [[ ! -S "$session_bus_dir/bus" ]] || ! kill -0 "$bus_pid" 2>/dev/null; then
        echo "D-Bus session did not become ready for UID $(id -u)" >&2
        exit 1
    fi
fi

Xvfb "$DISPLAY" -screen 0 "${NXFORGE_SCREEN_SIZE:-1600x900x24}" -nolisten tcp &
xvfb_pid=$!
children+=("$xvfb_pid")
for ((attempt = 0; attempt < 100; attempt++)); do
    if xdpyinfo >/dev/null 2>&1; then
        break
    fi
    kill -0 "$xvfb_pid"
    sleep 0.1
done
if ! xdpyinfo >/dev/null 2>&1; then
    echo "Xvfb did not become ready" >&2
    exit 1
fi

fluxbox &
fluxbox_pid=$!
children+=("$fluxbox_pid")

# Avalonia needs the window manager advertised on the display before it creates any windows.
wm_ready=false
for ((attempt = 0; attempt < 100; attempt++)); do
    if ! kill -0 "$fluxbox_pid" 2>/dev/null; then
        echo "Fluxbox exited before it became ready" >&2
        exit 1
    fi
    if xprop -root _NET_SUPPORTING_WM_CHECK 2>/dev/null | grep -q 'window id # 0x[1-9a-fA-F]'; then
        wm_ready=true
        break
    fi
    sleep 0.1
done
if ! "$wm_ready"; then
    echo "Fluxbox did not become ready" >&2
    exit 1
fi
x11vnc -display "$DISPLAY" -rfbport 5900 -nopw -forever -shared &
children+=("$!")
websockify --web /usr/share/novnc 6080 127.0.0.1:5900 &
children+=("$!")
while true; do
    dotnet /opt/nxforge/NxFileViewerFork.dll "$@" &
    viewer=$!
    wait -n "$viewer" "$fluxbox_pid" || true
    if ! kill -0 "$fluxbox_pid" 2>/dev/null; then
        echo "Fluxbox exited while NXForge was running" >&2
        kill "$viewer" 2>/dev/null || true
        wait "$viewer" 2>/dev/null || true
        exit 1
    fi

    set +e
    xmessage -center -buttons "App starten:0,Container neu starten:75,Container herunterfahren:1" \
        "NXForge wurde geschlossen.\n\nApp starten startet nur den Viewer erneut.\nContainer neu starten startet Viewer, X11, VNC und noVNC erneut."
    action=$?
    set -e
    case "$action" in
        0) continue ;;
        75) cleanup; exec "$0" "$@" ;;
        *) exit 0 ;;
    esac
done
