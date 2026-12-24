#!/bin/bash
# tools/perfgate/run.sh [--full] SCRATCH [OUT.json]: the perf regression gate's run, headless (CPU side only).
#   1. a fresh install: setup.tscn into SCRATCH/xdg (the UI code and caches), stopped once the flow scene starts;
#   2. sessions of the offline field + HUD (hud.tscn, MS2_PERF_GATE): the first as "install", then one "session"
#      (--full: two, as the baseline runs use);
#   3. the gpu session: the same session in a window on its own Xvnc display (Vulkan), for the render rows only
#      (gpu.*: GPU ms, draw calls, primitives, objects drawn, video memory); PERFGATE_GPU=0 skips it, and compare then
#      notes the gpu.* rows instead of checking them;
#   4. tools/PerfGate summarize: one JSON (OUT, default SCRATCH/run.json) of them.
# Needs MS2_DATA and MS2_NIFXML (the merge gate's: the raw KR Data and the external/nifxml submodule's nif.xml; the
# baseline holds the fingerprint of the inputs it was made with, see fingerprint below); GODOT (default godot-mono).
# SCRATCH must not exist or be empty; it is left for the caller, and holds the run's temporary files too.
# Compare with: dotnet run --project tools/PerfGate -- compare tools/perfgate/baseline.json OUT.json
set -u
n=2; [ "${1-}" = --full ] && { n=3; shift; }
[ $# -ge 1 ] || { echo "usage: tools/perfgate/run.sh [--full] SCRATCH [OUT.json]" >&2; exit 2; }
scratch=$(realpath -m "$1"); out=$(realpath -m "${2-$scratch/run.json}")
# the physical path: a tree reached through a symlink would be built under two paths, and the build then cleans the other's PerfGate.runtimeconfig.json
root=$(cd "$(dirname "$0")/../.." && pwd -P)
godot=${GODOT-godot-mono}
[ -n "${MS2_DATA-}" ] && [ -n "${MS2_NIFXML-}" ] || { echo "perfgate: set MS2_DATA and MS2_NIFXML" >&2; exit 2; }
mkdir -p "$scratch"
[ -z "$(ls -A "$scratch")" ] || { echo "perfgate: $scratch is not empty" >&2; exit 2; }
mkdir -p "$scratch/tmp"
# DOTNET_GCgen0size: the gen0 budget, which the runtime otherwise derives from the CPU's cache size, so the collection
# counts would differ between machines. 48 MB is the runtime's default cap (GCGen0MaxBudget), the value a large-cache CPU gets.
export XDG_DATA_HOME=$scratch/xdg TMPDIR=$scratch/tmp DOTNET_ROLL_FORWARD=Major DOTNET_GCgen0size=0x3000000
# The run must measure the committed code alone, whoever starts it. Two things from outside change what a session does and
# were not checked: an override.cfg beside project.godot (Godot loads it over the project settings: a lane's one with
# rendering/pathtracing/enabled=true put 10 more methods into the first options open, 58/59 against a limit of 57), and
# any MS2_* test hook left in the caller's environment (a lane's shell exports its scene knobs). The hooks are dropped here
# (the gate's own MS2_DATA, MS2_NIFXML and MS2_PERF_GATE* stay); an override.cfg stops the run, as it cannot be left out.
for f in "$root/game/override.cfg" "$(dirname "$(readlink -f "$(command -v "$godot")")")/override.cfg"; do
  [ -e "$f" ] && { echo "perfgate: $f changes the project settings of every session; remove it for the run" >&2; exit 2; }
done
dropped=
for v in $(compgen -v MS2_); do
  case $v in MS2_DATA|MS2_NIFXML|MS2_PERF_GATE|MS2_PERF_GATE_*) ;; *) unset "$v"; dropped="$dropped $v";; esac
done
[ -z "$dropped" ] || echo "perfgate: dropped from the environment:$dropped"
# The inputs' fingerprint, written into every session's result: nif.xml, Xml.m2d, and the pack indexes (every .m2h
# under the data folder, by path and content, in C-locale order, following links: a restored Data folder links them). compare exits 2 when it is not the baseline's.
fp() { sha256sum < "$1" | cut -c1-16; }
[ -f "$MS2_NIFXML" ] && [ -f "$MS2_DATA/Xml.m2d" ] || { echo "perfgate: no $MS2_NIFXML or $MS2_DATA/Xml.m2d" >&2; exit 2; }
idx=$(cd "$MS2_DATA" && find -L . -name '*.m2h' -type f | LC_ALL=C sort | while IFS= read -r f; do printf '%s %s\n' "$f" "$(sha256sum < "$f" | cut -c1-64)"; done | sha256sum | cut -c1-16)
export MS2_PERF_GATE_INPUTS="{\"nif.xml\":\"$(fp "$MS2_NIFXML")\",\"Xml.m2d\":\"$(fp "$MS2_DATA/Xml.m2d")\",\"pack_index\":\"$idx\"}"
echo "perfgate: inputs $MS2_PERF_GATE_INPUTS"
# PERFGATE_BASELINE (default the committed baseline; empty: no check, for the runs a new baseline is built from): a run
# on other inputs than the baseline's could only end in compare's exit 2, so it stops here, before the build
baseline=${PERFGATE_BASELINE-$root/tools/perfgate/baseline.json}
if [ -n "$baseline" ]; then
  python3 -c 'import json,sys; b=json.load(open(sys.argv[1])).get("inputs"); r=json.loads(sys.argv[2]); print("perfgate: baseline inputs", json.dumps(b, separators=(",", ":"))); sys.exit(0 if b == r else 1)' "$baseline" "$MS2_PERF_GATE_INPUTS" \
    || { echo "perfgate: inputs differ from $baseline's, rebuild the baseline (or set MS2_DATA and MS2_NIFXML to the merge gate's)" >&2; exit 2; }
fi
t0=$SECONDS
(cd "$root/game" && dotnet build -nologo -v q > "$scratch/build.log" 2>&1) || { echo "perfgate: game build failed ($scratch/build.log)" >&2; exit 2; }
dotnet build -nologo -v q "$root/tools/PerfGate" > "$scratch/build-tool.log" 2>&1 || { echo "perfgate: tool build failed" >&2; exit 2; }
gate="$root/tools/PerfGate/bin/Debug/net8.0/PerfGate.dll"
# every library's image must be of the same build (MVID): the game runs one with a missing or stale image under the JIT,
# silently, and every session logs how many it loaded precompiled, checked against this count below
libs=$(dotnet "$gate" images "$root/game/.godot/mono/temp/bin/Debug") || exit 2
echo "perfgate: $libs libraries, each with an image of its build"
cd "$root/game"
# setup: stops at its first "flow:" line (the launcher), as a player's first launch would go on to log in.
# It gets the launch arguments too: data with several languages asks for one first, which only --language answers here
timeout 600 "$godot" --headless --audio-driver Dummy --path . res://setup.tscn -- ${PERFGATE_ARGS-} > "$scratch/setup.log" 2>&1 & p=$!
for _ in $(seq 600); do sleep 1; grep -q "^flow:" "$scratch/setup.log" && break; kill -0 $p 2>/dev/null || break; done
kill $p 2>/dev/null; wait $p 2>/dev/null
grep -q "^flow:" "$scratch/setup.log" || { echo "perfgate: setup did not finish ($scratch/setup.log)" >&2; exit 2; }
echo "perfgate: setup $((SECONDS - t0)) s"
files=()
for i in $(seq $n); do
  c=session; [ $i = 1 ] && c=install
  MS2_PERF_GATE=$scratch/s$i.json MS2_PERF_GATE_CASE=$c timeout 300 "$godot" --headless --audio-driver Dummy --fixed-fps 60 \
    --path . res://ui/hud.tscn -- ${PERFGATE_ARGS-} > "$scratch/s$i.log" 2>&1
  [ -s "$scratch/s$i.json" ] || { echo "perfgate: session $i wrote no result ($scratch/s$i.log)" >&2; exit 2; }
  got=$(grep -o -m1 'libraries: [0-9]* precompiled' "$scratch/s$i.log" | tr -dc 0-9)
  [ "$got" = "$libs" ] || { echo "perfgate: session $i loaded ${got:-no} libraries precompiled, not $libs ($scratch/s$i.log: libraries:)" >&2; exit 2; }
  files+=("$scratch/s$i.json")
  echo "perfgate: session $i ($c) done, $((SECONDS - t0)) s"
done
if [ "${PERFGATE_GPU-1}" != 0 ]; then
  # an own X server: the first free display from 600 (Xvnc refuses a taken one, so two gates never share one)
  command -v Xvnc > /dev/null || { echo "perfgate: no Xvnc for the gpu session (PERFGATE_GPU=0 skips it)" >&2; exit 2; }
  xp=
  for d in $(seq 600 640); do
    [ -e /tmp/.X11-unix/X$d ] || [ -e /tmp/.X$d-lock ] && continue
    # no VNC TCP port (it would take viewers without a password): only a socket in the scratch folder, owner-only, named
    # relative to it (a socket path is capped at 107 bytes)
    (cd "$scratch" && exec Xvnc :$d -geometry 1280x720 -depth 24 -SecurityTypes None -rfbport -1 -rfbunixpath vnc.sock) > "$scratch/xvnc.log" 2>&1 & xp=$!
    for _ in $(seq 50); do [ -e /tmp/.X11-unix/X$d ] && break; kill -0 $xp 2> /dev/null || break; sleep 0.1; done
    [ -e /tmp/.X11-unix/X$d ] && kill -0 $xp 2> /dev/null && break
    kill $xp 2> /dev/null; wait $xp 2> /dev/null; xp=
  done
  [ -n "$xp" ] || { echo "perfgate: no free X display for the gpu session ($scratch/xvnc.log)" >&2; exit 2; }
  trap 'kill $xp 2> /dev/null' EXIT
  # vsync off: the window's GPU work per frame is what is measured, not the display's rate; --fixed-fps keeps the schedule
  MS2_PERF_GATE=$scratch/gpu.json MS2_PERF_GATE_CASE=gpu MS2_PERF_GATE_GPU=1 timeout 600 \
    env -u WAYLAND_DISPLAY -u DBUS_SESSION_BUS_ADDRESS XDG_SESSION_TYPE=x11 DISPLAY=:$d "$godot" --display-driver x11 \
    --rendering-driver vulkan --audio-driver Dummy --resolution 1280x720 --position 0,0 --fixed-fps 60 --disable-vsync \
    --path . res://ui/hud.tscn -- ${PERFGATE_ARGS-} > "$scratch/gpu.log" 2>&1
  kill $xp 2> /dev/null; wait $xp 2> /dev/null; trap - EXIT
  [ -s "$scratch/gpu.json" ] || { echo "perfgate: the gpu session wrote no result ($scratch/gpu.log)" >&2; exit 2; }
  got=$(grep -o -m1 'libraries: [0-9]* precompiled' "$scratch/gpu.log" | tr -dc 0-9)
  [ "$got" = "$libs" ] || { echo "perfgate: the gpu session loaded ${got:-no} libraries precompiled, not $libs ($scratch/gpu.log: libraries:)" >&2; exit 2; }
  grep -q '"device"' "$scratch/gpu.json" || { echo "perfgate: the gpu session has no device ($scratch/gpu.log)" >&2; exit 2; }
  files+=("$scratch/gpu.json")
  echo "perfgate: gpu session done on :$d ($(grep -o -m1 '"device": "[^"]*"' "$scratch/gpu.json")), $((SECONDS - t0)) s"
fi
dotnet "$gate" summarize "$out" "${files[@]}" || exit 2
echo "perfgate: $out, $((SECONDS - t0)) s"
