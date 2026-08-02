#!/usr/bin/env bash
# Controla el proceso del Editor de AGS en la Windows (cerrar/instalar DLL/reabrir)
# desde Linux via SSH. Necesario porque Windows bloquea el DLL del plugin
# (de Editor o de motor) mientras AGSEditor.exe sigue corriendo - hay que
# cerrarlo desde AFUERA del propio bridge, ya que el bridge vive dentro de
# ese mismo proceso y no puede reabrirse a si mismo.
#
# Soporta varias instancias del Editor abiertas a la vez (cada una con su
# propio proyecto): antes de cerrar, toma una foto de que proyecto tiene
# cargado cada una (via el registro de ClaudeBridge/instances) y al reabrir
# restaura cada uno con su proyecto original.
#
# Uso:
#   ./remote-control.sh status
#   ./remote-control.sh close [--force]
#   ./remote-control.sh open [ruta-a-Game.agf]   # default: tosti-aventura
#   ./remote-control.sh install <dll-local> [--force]
set -euo pipefail

SSH_HOST="tostiok@desktop-ck034iu.local"
SSHFS_ROOT="/home/kodear/mnt/tosti-adventure"
EDITOR_DIR_WIN='C:\Program Files (x86)\Adventure Game Studio 3.6.2'
EDITOR_DIR_MNT="$SSHFS_ROOT/C:/Program Files (x86)/Adventure Game Studio 3.6.2"
EDITOR_EXE_WIN="$EDITOR_DIR_WIN\\AGSEditor.exe"
DEFAULT_GAME_AGF_WIN='C:\Users\lisan\OneDrive\Documentos\Adventure Game Studio\tosti-aventura\Game.agf'
INSTANCES_MNT="$SSHFS_ROOT/C:/Users/lisan/AppData/Local/Temp/ClaudeBridge/instances"

ssh_cmd() { ssh "$SSH_HOST" "$@"; }

CONFIG_MNT="$SSHFS_ROOT/C:/Users/lisan/AppData/Roaming/ClaudeBridge/config.json"

# El bridge esta cerrado mientras no haya claves creadas, asi que este script
# necesita una para poder hablarle (ping para descubrir instancias, save_game
# antes de cerrar). Toma la primera del config - alcanza cualquiera, porque
# ping es lectura; para save_game hace falta una con permiso write, y si la
# primera no lo tiene se prefiere una que si.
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
# Preferir una clave con permiso de escritura (save_game la necesita).
for k in keys:
    if k.get("scope") == "write":
        print(k.get("token", "")); sys.exit(0)
print(keys[0].get("token", ""))
PY
}

# cmd.exe no agrupa con comillas simples (las pasa literales) - el body JSON
# hay que mandarlo entre comillas dobles con las internas escapadas (\").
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

# Llena los arrays globales PORTS/PIDS/PROJECTS con cada instancia registrada
# en ClaudeBridge/instances cuyo bridge responda ping ahora mismo (un archivo
# puede quedar huerfano si esa instancia crasheo sin cerrar limpio).
snapshot_instances() {
    PORTS=(); PIDS=(); PROJECTS=()
    local f port pid project
    for f in "$INSTANCES_MNT"/*.json; do
        [ -e "$f" ] || continue
        port=$(grep -o '"port":[0-9]*' "$f" | grep -o '[0-9]*')
        pid=$(grep -o '"pid":[0-9]*' "$f" | grep -o '[0-9]*')
        project=$(grep -o '"project":"[^"]*"' "$f" | sed 's/^[^:]*:"\(.*\)"$/\1/; s/\\\\/\\/g')
        [ -n "$port" ] || continue
        # Cualquier respuesta (incluido un 401 por bridge cerrado sin claves)
        # prueba que la instancia esta viva; si el puerto esta muerto, curl no
        # devuelve nada. Antes se exigia '"ok":true', lo que hacia que un
        # bridge cerrado se viera como instancia inexistente y no se reabriera.
        [ -n "$(bridge_post "$port" ping 2>/dev/null)" ] || continue
        PORTS+=("$port"); PIDS+=("$pid"); PROJECTS+=("$project")
    done
}

cmd_status() {
    local pids
    pids="$(running_pids)"
    if [ -z "$pids" ]; then
        echo "Editor: cerrado"
        return 0
    fi
    echo "Editor: corriendo (PIDs: $(echo "$pids" | tr '\n' ' '))"
    snapshot_instances
    if [ ${#PORTS[@]} -eq 0 ]; then
        echo "Bridge: ninguna instancia responde"
        return 0
    fi
    local i
    for i in "${!PORTS[@]}"; do
        echo "  - puerto ${PORTS[$i]} (PID ${PIDS[$i]}): ${PROJECTS[$i]}"
    done
}

cmd_close() {
    local force="${1:-}"
    if ! is_running; then
        echo "Editor ya estaba cerrado."
        PORTS=(); PIDS=(); PROJECTS=()
        return 0
    fi
    snapshot_instances
    if [ ${#PORTS[@]} -eq 0 ]; then
        echo "AVISO: hay AGSEditor.exe corriendo pero ningún bridge responde (¿crasheado?)." >&2
        if [ "$force" != "--force" ]; then
            echo "No se puede confirmar que no haya cambios sin guardar. Pasá --force para cerrar igual." >&2
            return 1
        fi
    fi
    local i result
    for i in "${!PORTS[@]}"; do
        echo "Guardando: ${PROJECTS[$i]} (puerto ${PORTS[$i]})"
        result=$(bridge_post "${PORTS[$i]}" save_game)
        if ! echo "$result" | grep -q '"ok":true'; then
            if [ "$force" != "--force" ]; then
                echo "ERROR: save_game falló en puerto ${PORTS[$i]}: $result" >&2
                return 1
            fi
            echo "AVISO: save_game falló ($result), cerrando igual por --force." >&2
        fi
    done
    echo "Cerrando todas las instancias del Editor..."
    ssh_cmd 'taskkill /IM AGSEditor.exe' >/dev/null 2>&1 || true
    for _ in $(seq 1 10); do
        is_running || { echo "Cerrado."; return 0; }
        sleep 1
    done
    echo "Sigue vivo, forzando cierre (/F)..."
    ssh_cmd 'taskkill /F /IM AGSEditor.exe' >/dev/null 2>&1 || true
    for _ in $(seq 1 10); do
        is_running || { echo "Cerrado."; return 0; }
        sleep 1
    done
    echo "ERROR: no se pudo cerrar el Editor." >&2
    return 1
}

# Abre una sola instancia con el .agf dado. sshd corre como servicio (sin
# escritorio interactivo): "start" no puede lanzar una GUI desde ahi. Se usa
# una tarea programada de un solo uso con /it ("run only if user is logged on
# interactively") para que el proceso arranque en la sesion de escritorio
# real del usuario, y se borra apenas se dispara.
open_one() {
    local agf_win="$1" task="ClaudeAgsOpen"
    local tr_arg
    tr_arg=$(printf '\\"%s\\" \\"%s\\"' "$EDITOR_EXE_WIN" "$agf_win")
    ssh_cmd "schtasks /create /tn $task /tr \"$tr_arg\" /sc once /st 23:59 /ru tostiok /it /f" >/dev/null
    ssh_cmd "schtasks /run /tn $task" >/dev/null
    ssh_cmd "schtasks /delete /tn $task /f" >/dev/null 2>&1 || true
}

cmd_open() {
    local agf_win="${1:-$DEFAULT_GAME_AGF_WIN}"
    echo "Abriendo: $agf_win"
    local before after
    before="$(running_pids | wc -l)"
    open_one "$agf_win"
    for _ in $(seq 1 20); do
        after="$(running_pids | wc -l)"
        [ "$after" -gt "$before" ] && { echo "Abierto."; return 0; }
        sleep 1
    done
    echo "ERROR: no arrancó a tiempo." >&2
    return 1
}

# Reabre cada proyecto de la última foto tomada por snapshot_instances
# (PROJECTS[], seteado por cmd_close antes de cerrar).
reopen_snapshot() {
    if [ ${#PROJECTS[@]} -eq 0 ]; then
        echo "Nada que reabrir (no había ninguna instancia con bridge vivo antes de cerrar)."
        return 0
    fi
    local p
    for p in "${PROJECTS[@]}"; do
        cmd_open "$p\\Game.agf"
    done
}

cmd_install() {
    local dll="$1" force="${2:-}"
    [ -f "$dll" ] || { echo "ERROR: no existe $dll" >&2; return 1; }
    cmd_close "$force"
    local expected=${#PROJECTS[@]}
    echo "Copiando $(basename "$dll")..."
    cp "$dll" "$EDITOR_DIR_MNT/"
    if [ "$expected" -eq 0 ]; then
        echo "No había ninguna instancia corriendo antes de cerrar - no se reabre nada, abrí a mano si hace falta."
        return 0
    fi
    reopen_snapshot
    echo "Esperando que los $expected bridge(s) levanten..."
    for _ in $(seq 1 20); do
        snapshot_instances
        [ ${#PORTS[@]} -ge "$expected" ] && break
        sleep 1
    done
    if [ ${#PORTS[@]} -lt "$expected" ]; then
        echo "AVISO: esperaba $expected bridge(s) activos, respondieron ${#PORTS[@]}." >&2
    else
        echo "Bridges activos: ${PORTS[*]}"
    fi
}

case "${1:-}" in
    status)  cmd_status ;;
    close)   cmd_close "${2:-}" ;;
    open)    cmd_open "${2:-}" ;;
    install) cmd_install "${2:?falta la ruta del DLL}" "${3:-}" ;;
    *) echo "Uso: $0 {status|close [--force]|open [agf]|install <dll> [--force]}" >&2; exit 1 ;;
esac
