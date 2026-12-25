#!/bin/bash
# server-restart.sh <empty folder>: the restart check (game/tests/ServerRestartCheck.cs) on the display $DISPLAY. The clients start each other, so this
# waits for the last one's word. MS2_DATA is the common folder, MS2_GMS2_DATA the other server's; GODOT is the engine.
# exit 0 = every client was right, 1 = one was not, 2 = no end within LIMIT seconds (300).
out=${1:?folder}; mkdir -p "$out/xdg" || exit 2
export XDG_DATA_HOME=$out/xdg; report=$out/xdg/godot/app_userdata/MS2Godot/server-restart-check.txt
[ -e "$report" ] && { echo "$out is of another run"; exit 2; }
cd "$(dirname "$(realpath "$0")")/../../game" || exit 2
"${GODOT:-godot-mono}" --log-file "$out/godot.log" ${ENGINE_ARGS---display-driver x11 --audio-driver Dummy} res://tests/server_restart.tscn -- --options-file "$out/GameOption.xml" > "$out/out.log" 2>&1
for ((i = 0; i < ${LIMIT:-300}; i++)); do grep -q '^end: ' "$report" 2>/dev/null && break; sleep 1; done
cat "$report"; sleep 2; grep -q '^end: ok' "$report" && exit 0; grep -q '^end: ' "$report" && exit 1; exit 2
