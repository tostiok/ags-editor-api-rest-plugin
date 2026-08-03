#!/usr/bin/env bash
# Controls the AGS Editor process on Windows (close/install DLL/reopen) from
# Linux over SSH. Needed because Windows locks the plugin DLL (Editor or
# engine plugin) while AGSEditor.exe is still running - it has to be closed
# from OUTSIDE the bridge itself, since the bridge lives inside that same
# process and cannot reopen itself.
#
# Supports several Editor instances open at once (each with its own
# project): before closing, it snapshots which project each one has loaded
# (via the AgsRestApi/instances registry) and restores each one with its
# original project on reopen.
#
# Usage:
#   ./remote-control.sh status
#   ./remote-control.sh close [--force]
#   ./remote-control.sh open [path-to-Game.agf]   # default: $DEFAULT_GAME_AGF_WIN
#   ./remote-control.sh install <local-dll> [--force]
#
# Configuration (required, set as environment variables - there are no
# built-in defaults, since they are specific to your machine):
#   AGS_SSH_HOST           ssh destination for the Windows machine, e.g. user@host.local
#   AGS_SSHFS_ROOT         local mount point of that machine's C: drive, e.g. /mnt/windows
#   AGS_EDITOR_DIR_WIN     AGS Editor install folder, Windows path, e.g. 'C:\Program Files (x86)\Adventure Game Studio 3.6.2'
#   AGS_DEFAULT_GAME_AGF_WIN   default Game.agf to open, Windows path
#   AGS_APPDATA_USER       Windows account whose AppData holds AgsRestApi's config/instance files
#   AGS_DESKTOP_USER       Windows account logged into the interactive desktop session
#                          (the "/ru" target for the scheduled task that opens the Editor -
#                          often the same as AGS_APPDATA_USER, but not necessarily: it can be
#                          a different account than the one whose profile the game lives under)
set -euo pipefail

: "${AGS_SSH_HOST:?set AGS_SSH_HOST, e.g. user@host.local}"
: "${AGS_SSHFS_ROOT:?set AGS_SSHFS_ROOT to the local mount point of the Windows C: drive}"
: "${AGS_EDITOR_DIR_WIN:?set AGS_EDITOR_DIR_WIN to the AGS Editor install folder (Windows path)}"
: "${AGS_DEFAULT_GAME_AGF_WIN:?set AGS_DEFAULT_GAME_AGF_WIN to the Game.agf to open by default (Windows path)}"
: "${AGS_APPDATA_USER:?set AGS_APPDATA_USER to the Windows account whose AppData holds the AgsRestApi files}"
: "${AGS_DESKTOP_USER:?set AGS_DESKTOP_USER to the Windows account logged into the interactive desktop}"

SSH_HOST="$AGS_SSH_HOST"
SSHFS_ROOT="$AGS_SSHFS_ROOT"
EDITOR_DIR_WIN="$AGS_EDITOR_DIR_WIN"
EDITOR_DIR_MNT="$SSHFS_ROOT/${EDITOR_DIR_WIN//\\//}"
EDITOR_EXE_WIN="$EDITOR_DIR_WIN\\AGSEditor.exe"
DEFAULT_GAME_AGF_WIN="$AGS_DEFAULT_GAME_AGF_WIN"
INSTANCES_MNT="$SSHFS_ROOT/C:/Users/$AGS_APPDATA_USER/AppData/Local/Temp/AgsRestApi/instances"

ssh_cmd() { ssh "$SSH_HOST" "$@"; }

CONFIG_MNT="$SSHFS_ROOT/C:/Users/$AGS_APPDATA_USER/AppData/Roaming/AgsRestApi/config.json"

# The bridge is closed as long as no keys exist, so this script needs one to
# talk to it (ping to discover instances, save_game before closing). Takes
# the first key from the config - any key works, since ping is read-only;
# save_game needs a write key, and prefers one that has it if the first
# does not.
bridge_token() {
    [ -f "$CONFIG_MNT" ] || return 0
    python3 - "$CONFIG_MNT" <<'PY' 2>/dev/null || true
import json, sys
try:
    keys = json.load(open(sys.argv[1])).get("keys", [])
except Exception:
    sys.exit(0)
if not keys:
    sys.exit(0)
# Prefer a key with write permission (save_game needs it).
for k in keys:
    if k.get("scope") == "write":
        print(k.get("token", "")); sys.exit(0)
print(keys[0].get("token", ""))
PY
}

# cmd.exe does not group with single quotes (it passes them through literally)
# - the JSON body has to go in double quotes with the inner ones escaped (\").
bridge_post() {
    local port="$1" action="$2"
    local body="{\\\"action\\\":\\\"$action\\\"}"
    local token auth=""
    token="$(bridge_token)"
    [ -n "$token" ] && auth="-H \"Authorization: Bearer $token\" "
    ssh_cmd "curl -s -m 5 -X POST $auth http://localhost:$port/ -d \"$body\""
}

running_pids() {
    ssh_cmd 'tasklist /FI "IMAGENAME eq AGSEditor.exe" /NH /FO CSV' 2>/dev/null \
        | grep -i AGSEditor.exe | cut -d',' -f2 | tr -d '"' || true
}

is_running() { [ -n "$(running_pids)" ]; }

# Fills the global arrays PORTS/PIDS/PROJECTS with every instance registered
# under AgsRestApi/instances whose bridge answers ping right now (a file can
# be left orphaned if that instance crashed without closing cleanly).
snapshot_instances() {
    PORTS=(); PIDS=(); PROJECTS=()
    local f port pid project
    for f in "$INSTANCES_MNT"/*.json; do
        [ -e "$f" ] || continue
        port=$(grep -o '"port":[0-9]*' "$f" | grep -o '[0-9]*')
        pid=$(grep -o '"pid":[0-9]*' "$f" | grep -o '[0-9]*')
        project=$(grep -o '"project":"[^"]*"' "$f" | sed 's/^[^:]*:"\(.*\)"$/\1/; s/\\\\/\\/g')
        [ -n "$port" ] || continue
        # Any response (including a 401 from a bridge with no keys) proves
        # the instance is alive; if the port is dead, curl returns nothing.
        # This used to require '"ok":true', which made a closed bridge look
        # like a nonexistent instance and it never got reopened.
        [ -n "$(bridge_post "$port" ping 2>/dev/null)" ] || continue
        PORTS+=("$port"); PIDS+=("$pid"); PROJECTS+=("$project")
    done
}

cmd_status() {
    local pids
    pids="$(running_pids)"
    if [ -z "$pids" ]; then
        echo "Editor: closed"
        return 0
    fi
    echo "Editor: running (PIDs: $(echo "$pids" | tr '\n' ' '))"
    snapshot_instances
    if [ ${#PORTS[@]} -eq 0 ]; then
        echo "Bridge: no instance responding"
        return 0
    fi
    local i
    for i in "${!PORTS[@]}"; do
        echo "  - port ${PORTS[$i]} (PID ${PIDS[$i]}): ${PROJECTS[$i]}"
    done
}

cmd_close() {
    local force="${1:-}"
    if ! is_running; then
        echo "Editor was already closed."
        PORTS=(); PIDS=(); PROJECTS=()
        return 0
    fi
    snapshot_instances
    if [ ${#PORTS[@]} -eq 0 ]; then
        echo "WARNING: AGSEditor.exe is running but no bridge is responding (crashed?)." >&2
        if [ "$force" != "--force" ]; then
            echo "Cannot confirm there are no unsaved changes. Pass --force to close anyway." >&2
            return 1
        fi
    fi
    local i result
    for i in "${!PORTS[@]}"; do
        echo "Saving: ${PROJECTS[$i]} (port ${PORTS[$i]})"
        result=$(bridge_post "${PORTS[$i]}" save_game)
        if ! echo "$result" | grep -q '"ok":true'; then
            if [ "$force" != "--force" ]; then
                echo "ERROR: save_game failed on port ${PORTS[$i]}: $result" >&2
                return 1
            fi
            echo "WARNING: save_game failed ($result), closing anyway because of --force." >&2
        fi
    done
    echo "Closing every Editor instance..."
    ssh_cmd 'taskkill /IM AGSEditor.exe' >/dev/null 2>&1 || true
    for _ in $(seq 1 10); do
        is_running || { echo "Closed."; return 0; }
        sleep 1
    done
    echo "Still alive, forcing shutdown (/F)..."
    ssh_cmd 'taskkill /F /IM AGSEditor.exe' >/dev/null 2>&1 || true
    for _ in $(seq 1 10); do
        is_running || { echo "Closed."; return 0; }
        sleep 1
    done
    echo "ERROR: could not close the Editor." >&2
    return 1
}

# Opens a single instance with the given .agf. sshd runs as a service (no
# interactive desktop): "start" cannot launch a GUI from there. A one-shot
# scheduled task with /it ("run only if user is logged on interactively") is
# used so the process starts in the user's real desktop session, and it is
# deleted right after it fires.
open_one() {
    local agf_win="$1" task="AgsRestApiOpen"
    local tr_arg
    tr_arg=$(printf '\\"%s\\" \\"%s\\"' "$EDITOR_EXE_WIN" "$agf_win")
    ssh_cmd "schtasks /create /tn $task /tr \"$tr_arg\" /sc once /st 23:59 /ru $AGS_DESKTOP_USER /it /f" >/dev/null
    ssh_cmd "schtasks /run /tn $task" >/dev/null
    ssh_cmd "schtasks /delete /tn $task /f" >/dev/null 2>&1 || true
}

cmd_open() {
    local agf_win="${1:-$DEFAULT_GAME_AGF_WIN}"
    echo "Opening: $agf_win"
    local before after
    before="$(running_pids | wc -l)"
    open_one "$agf_win"
    for _ in $(seq 1 20); do
        after="$(running_pids | wc -l)"
        [ "$after" -gt "$before" ] && { echo "Opened."; return 0; }
        sleep 1
    done
    echo "ERROR: did not start in time." >&2
    return 1
}

# Reopens each project from the last snapshot taken by snapshot_instances
# (PROJECTS[], set by cmd_close before closing).
reopen_snapshot() {
    if [ ${#PROJECTS[@]} -eq 0 ]; then
        echo "Nothing to reopen (no instance had a live bridge before closing)."
        return 0
    fi
    local p
    for p in "${PROJECTS[@]}"; do
        cmd_open "$p\\Game.agf"
    done
}

cmd_install() {
    local dll="$1" force="${2:-}"
    [ -f "$dll" ] || { echo "ERROR: $dll does not exist" >&2; return 1; }
    cmd_close "$force"
    local expected=${#PROJECTS[@]}
    echo "Copying $(basename "$dll")..."
    cp "$dll" "$EDITOR_DIR_MNT/"
    if [ "$expected" -eq 0 ]; then
        echo "No instance was running before closing - nothing to reopen, open one by hand if needed."
        return 0
    fi
    reopen_snapshot
    echo "Waiting for the $expected bridge(s) to come up..."
    for _ in $(seq 1 20); do
        snapshot_instances
        [ ${#PORTS[@]} -ge "$expected" ] && break
        sleep 1
    done
    if [ ${#PORTS[@]} -lt "$expected" ]; then
        echo "WARNING: expected $expected active bridge(s), got ${#PORTS[@]}." >&2
    else
        echo "Active bridges: ${PORTS[*]}"
    fi
}

case "${1:-}" in
    status)  cmd_status ;;
    close)   cmd_close "${2:-}" ;;
    open)    cmd_open "${2:-}" ;;
    install) cmd_install "${2:?missing DLL path}" "${3:-}" ;;
    *) echo "Usage: $0 {status|close [--force]|open [agf]|install <dll> [--force]}" >&2; exit 1 ;;
esac
