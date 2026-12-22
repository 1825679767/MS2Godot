#!/bin/bash
# tools/windowcompare/run.sh OUT [scene arguments]: one session of res://tests/window_compare.tscn (a window's modes side by side;
# the arguments are in game/tests/WindowCompareCheck.cs) in an own Xvnc with Vulkan. Writes OUT/<time>.json, .log and a picture per
# mode. Build game/ first, and build nothing while it runs. One data set per OUT.
#   MS2_DATA, MS2_NIFXML  as for the perf gate (default nif.xml: external/nifxml of this tree)
#   WINCMP_XDG            the settings folder with the translated UI code (default OUT/xdg; made by the setup scene when it has none)
#   WINCMP_DISPLAY        the display number (default 470), WINCMP_LIMIT seconds (default 1500)
# A session counts only with the translated UI code and the precompiled libraries, as a player has them: else exit 4, no result.
set -u
[ $# -ge 1 ] && [ -n "${MS2_DATA:-}" ] || { sed -n 2,9p "$0"; exit 2; }
tree=$(cd "$(dirname "$0")/../.." && pwd); out=$(realpath -m "$1"); shift
d=${WINCMP_DISPLAY:-470}; tag=$(date -u +%H%M%S); size=1280x720
a=("$@"); for i in "${!a[@]}"; do [ "${a[$i]}" = --size ] && size=${a[$((i + 1))]}; done
mkdir -p "$out/tmp" "$out/x$d"
export MS2_NIFXML=${MS2_NIFXML:-$tree/external/nifxml/nif.xml} XDG_DATA_HOME=${WINCMP_XDG:-$out/xdg} TMPDIR=$out/tmp \
  DOTNET_ROLL_FORWARD=Major DOTNET_GCgen0size=0x3000000
cd "$tree/game" || exit 2
if ! ls "$XDG_DATA_HOME"/godot/app_userdata/MS2Godot/uigen/*/*.dll > /dev/null 2>&1; then
  # the first launch's setup, stopped once the tables are written (the language is picked, or it would wait for a player)
  env -u DISPLAY -u WAYLAND_DISPLAY timeout 900 godot-mono --headless --audio-driver Dummy --path . res://setup.tscn -- --language 0 > "$out/setup.log" 2>&1 & p=$!
  while kill -0 $p 2> /dev/null; do grep -qE "table cache built|^flow:" "$out/setup.log" && { sleep 3; kill $p; }; sleep 1; done
  wait $p 2> /dev/null
fi
[ -e "/tmp/.X11-unix/X$d" ] && { echo "display $d is taken (WINCMP_DISPLAY)"; exit 2; }
(cd "$out/x$d" && exec Xvnc ":$d" -geometry "$size" -depth 24 -SecurityTypes None -rfbport -1 -rfbunixpath vnc.sock) > "$out/xvnc.log" 2>&1 & xp=$!
trap 'kill $xp 2> /dev/null' EXIT
for _ in $(seq 40); do [ -e "/tmp/.X11-unix/X$d" ] && break; sleep 0.25; done
env -u WAYLAND_DISPLAY -u DBUS_SESSION_BUS_ADDRESS XDG_SESSION_TYPE=x11 DISPLAY=":$d" dbus-run-session -- timeout "${WINCMP_LIMIT:-1500}" \
  godot-mono --display-driver x11 --rendering-driver vulkan --audio-driver Dummy --resolution "$size" --position 0,0 --disable-vsync \
  --log-file "$out/godot-$tag.log" --path . res://tests/window_compare.tscn -- --out "$out/$tag.json" "$@" > "$out/$tag.log" 2>&1
rc=$?
if grep -aq "runs interpreted" "$out/$tag.log" || ! grep -aqE "libraries: [1-9][0-9]* precompiled" "$out/$tag.log"; then
  rm -f "$out/$tag.json"; echo "not counted: no translated UI code or no precompiled libraries in this session"; rc=4
fi
echo "rc $rc $tag load $(cut -d' ' -f1-3 /proc/loadavg)"; grep -a "window compare" "$out/$tag.log" | cut -c1-300; exit $rc
