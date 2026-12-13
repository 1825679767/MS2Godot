#!/bin/bash
# tools/shadercheck/run.sh: the shader compile check (game/tests/ShaderCompileCheck.cs) on a real Vulkan device.
# Draws every shader form the game builds once, so the renderer compiles it, and prints one "SHADER FAIL <form>: <error>"
# line per form that does not compile and a final "SHADER COMPILE CHECK: <n> forms, <f> failing" line.
# Exit 0 when every form compiled, 1 when a form failed, 2 when the check could not run (no Vulkan device, past its limit),
# 124/137 when the process was stopped by the time limit (137 with a result line: that result). The game project must be built first (dotnet build game).
#   DISPLAY               an X display to draw on; unset: the script starts its own Xvnc and stops it again
#   SHADERCHECK_DEVICE    lavapipe: the software Vulkan device (VK_ICD_FILENAMES of its icd file); unset: the machine's device
#   SHADERCHECK_OUT       the folder for the engine log and the run output (default: tmp under the tree's parent folder)
#   SHADERCHECK_TIMEOUT   seconds the run may take (default 720; the scene stops itself at 600)
#   SHADERCHECK_GAME      the game project folder to check (default game/ of this tree; a copy with a changed shader folder to try the check on)
#   SHADERCHECK_MODE      parse: build every form but draw none (the shader language errors only; fast, also on lavapipe); unset: draw every form once
#   GODOT                 the engine binary (default godot-mono)
#   SHADERCHECK_INJECT    show or late: the scene logs a made-up error from a worker thread in its third batch (proves such errors fail the run)
# The forms with RT are the path tracer's branch (the engine adds RT for its hit shaders, the game never defines it) parsed and
# drawn as a raster shader: marked "(RT branch parsed as raster)" and counted apart in the "forms per shader" line. The path
# tracer's own hit-shader build is not checked here.
# An engine that dies of a signal (rc >= 128) after it printed the result line (a crash at teardown) gives the result's code,
# 0 for no failing form, else 1, and a note; without the result line the signal's rc stays.
# Killing this script (TERM, INT) stops its Xvnc and the engine as well.
# The engine's shader cache goes to a fresh folder, so every form is compiled and none read back from an earlier run.
set -u
tree=$(cd "$(dirname "$0")/../.." && pwd)
out=${SHADERCHECK_OUT:-$(dirname "$tree")/tmp/shadercheck}
mkdir -p "$out"
rm -rf "$out/xdg"
xpid=
tpid=
stop() { [ -z "$tpid" ] || kill "$tpid" 2>/dev/null; [ -z "$xpid" ] || kill "$xpid" 2>/dev/null; }
trap stop EXIT
trap 'exit 143' TERM INT
if [ -z "${DISPLAY:-}" ]; then
  for n in $(seq 880 899); do
    [ -e "/tmp/.X11-unix/X$n" ] && continue
    Xvnc ":$n" -geometry 800x600 -depth 24 -SecurityTypes None -localhost -rfbport $((5000 + n)) > "$out/xvnc.log" 2>&1 &
    xpid=$!
    sleep 2
    if kill -0 "$xpid" 2>/dev/null; then export DISPLAY=":$n"; break; fi
    xpid=
  done
  [ -n "${DISPLAY:-}" ] || { echo "shadercheck: no display and no Xvnc could be started" >&2; exit 2; }
fi
if [ "${SHADERCHECK_DEVICE:-}" = lavapipe ]; then
  export VK_ICD_FILENAMES=${LAVAPIPE_ICD:-/usr/share/vulkan/icd.d/lvp_icd.json}
fi
start=$(date +%s)
# in the background, so a TERM to this script reaches the trap while the engine runs (timeout passes it on to the engine)
timeout -k 20 "${SHADERCHECK_TIMEOUT:-720}" env -u WAYLAND_DISPLAY -u DBUS_SESSION_BUS_ADDRESS XDG_SESSION_TYPE=x11 \
  XDG_DATA_HOME="$out/xdg" SHADERCHECK_MODE="${SHADERCHECK_MODE:-}" DOTNET_ROLL_FORWARD=Major DRI_PRIME=0 \
  "${GODOT:-godot-mono}" --display-driver x11 --audio-driver Dummy --resolution 640x480 --position 0,0 \
  --log-file "$out/godot.log" --path "${SHADERCHECK_GAME:-$tree/game}" res://tests/shader_compile.tscn > "$out/run.out" 2>&1 &
tpid=$!
wait "$tpid"
rc=$?
tpid=
grep -a -E '^(SHADER FAIL|SHADER COMPILE CHECK|forms per shader)' "$out/run.out" | cut -c1-400
grep -a -m1 -E '^Vulkan ' "$out/run.out"
if [ "$rc" -ge 128 ]; then
  # the engine died of a signal: when it did so at teardown, after the scene printed its result, the result stands
  res=$(grep -a -E '^SHADER COMPILE CHECK: [0-9]+ forms, [0-9]+ failing' "$out/run.out" | tail -1)
  if [ -n "$res" ]; then
    failing=$(sed -E 's/^SHADER COMPILE CHECK: [0-9]+ forms, ([0-9]+) failing.*/\1/' <<< "$res")
    was=$rc
    rc=1; [ "$failing" -eq 0 ] && rc=0
    echo "shadercheck: the engine aborted at teardown (rc $was) after the result line; taking the result from it"
  fi
fi
echo "shadercheck: rc=$rc, $(( $(date +%s) - start )) s, log $out/run.out"
exit "$rc"
