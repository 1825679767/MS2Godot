#!/bin/bash
# tools/scenes/before-merge.sh [scene ...]: the short check scenes every merge has to pass, on both data sets at once (under a
# minute). They read the game's own code by reflection (fields of the kept channel change), so a merge that adds state turns them
# red with nothing else failing. The game project must be built first (dotnet build game).
# Exit 0 when every scene passed, 1 when one failed, 2 when they could not run.
#   MS2_DATA, MS2_GMS2_DATA   the two data folders (both required)
#   MS2_NIFXML                nif.xml (default: external/nifxml/nif.xml of this tree)
#   DISPLAY                   an X display to draw on; unset: the script starts its own Xvnc and stops it again
#   SCENES_OUT                the folder for the logs (default: tmp/before-merge under the tree's parent folder)
#   SCENES_TIMEOUT            seconds a scene may run (default 120)
set -u
tree=$(cd "$(dirname "$0")/../.." && pwd)
[ $# -gt 0 ] || set -- seamless_sweep seamless_effects
[ -n "${MS2_DATA:-}" ] && [ -n "${MS2_GMS2_DATA:-}" ] || { echo "before-merge: set MS2_DATA and MS2_GMS2_DATA" >&2; exit 2; }
out=${SCENES_OUT:-$(dirname "$tree")/tmp/before-merge}
mkdir -p "$out"
export SCENES_TIMEOUT=${SCENES_TIMEOUT:-120} XDG_SESSION_TYPE=x11
unset WAYLAND_DISPLAY DBUS_SESSION_BUS_ADDRESS
xpid=
trap '[ -z "$xpid" ] || kill "$xpid" 2>/dev/null' EXIT
trap 'exit 143' TERM INT
if [ -z "${DISPLAY:-}" ]; then
  for n in $(seq 5140 5159); do
    [ ! -e "/tmp/.X11-unix/X$n" ] && [ ! -e "/tmp/.X$n-lock" ] || continue
    Xvnc ":$n" -geometry 1280x720 -depth 24 -SecurityTypes None -localhost -nolisten tcp > "$out/xvnc.log" 2>&1 < /dev/null &
    xpid=$!
    for _ in $(seq 100); do
      kill -0 "$xpid" 2>/dev/null || break
      xdpyinfo -display ":$n" > /dev/null 2>&1 && { export DISPLAY=":$n"; break 2; }
      sleep 0.1
    done
    kill "$xpid" 2>/dev/null; xpid=
  done
  [ -n "${DISPLAY:-}" ] || { echo "before-merge: no display and no Xvnc could be started" >&2; exit 2; }
fi
start=$(date +%s)
one() { MS2_DATA=$2 SCENES_OUT=$out/$1 XDG_DATA_HOME=$out/$1/xdg bash "$tree/tools/scenes/run-all.sh" "${@:3}" > "$out/$1.log" 2>&1; }
one first "$MS2_DATA" "$@" & a=$!
one second "$MS2_GMS2_DATA" "$@" & b=$!
wait "$a"; ra=$?
wait "$b"; rb=$?
rc=0
for r in "first $ra" "second $rb"; do
  [ "${r#* }" = 0 ] && continue
  rc=1
  echo "before-merge: the ${r% *} data set, rc ${r#* }:"
  tail -n 20 "$out/${r% *}.log"
done
echo "before-merge: rc=$rc, $(( $(date +%s) - start )) s, logs $out"
exit "$rc"
