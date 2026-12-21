#!/bin/bash
# GPU/CPU census on this machine's own display: how a frame splits between the CPU (main thread, render submission) and the
# GPU, with a real present (not a test X server's copy).
#
#   *** This opens a game window (1280x720) on your desktop for about 7-8 minutes: one run per case, ~70 s each (all six
#   *** took 429 s on an RTX 3060), after a release export (a few minutes, no window) unless -e names one. Keep the
#   *** window visible and leave the machine alone meanwhile: anything else on the GPU or CPU shows up in the numbers.
#
# No server, no network, no database: each case is the offline field (--field) with the census node (game/tests/GpuCensus.cs),
# started through the setup screen, which goes on to the field instead of the launcher (no login). Sound is off.
#
#   tools/perfgate/census.sh [-e EXPORT_DIR] [-o OUT_DIR] [CASE...]
#     -e  a release export (its MS2Godot.x86_64) of this commit or later; without -e one is made in build/census/export
#         (GODOT names the editor, default godot-mono; GODOT_TEMPLATE a release template binary when Godot's export
#         templates are not installed: the Linux preset's custom template is set for the export, then put back)
#     -o  where the logs, screenshots and the table go (default build/census/<UTC time>)
#     CASE: tria_walk tria_spot mobs42 boss3 slime5 bf_empty (the default: all six); also tria_spot2 slime1 dg_empty
#           bb10 br10 (10 of one heavy boss: Black Bean, Blue Rook); town50 (a town crowd of 50 other players: both
#           genders, every job, starter looks; idle, walking and casting, emotions; MS2_CENSUS_ANIM picks the animation mode)
#           town50_far (the same crowd 2200-2600 from the PC, past the far update distance), bb10_far br10_far (bb10 and
#           br10 2300 in front of the PC)
#   Data: MS2_DATA / MS2_NIFXML from the environment, else game/local.cfg, else the game's user settings.cfg [paths].
#   Display: the session's own (DISPLAY / WAYLAND_DISPLAY); CENSUS_DISPLAY_DRIVER=x11 or wayland picks Godot's display driver
#   (default: Godot's own choice, as the game starts).
#   CENSUS_ARGS: more Godot options for every case, e.g. "--render-thread safe" (docs/render-thread.md).
#   CENSUS_USER_ARGS: more game options (after --) for every case, e.g. "--update-far-every-frame" (the far gate off: A/B).
#
# Writes OUT_DIR/census.md: per case the frame time, the GPU time, the render thread's CPU time, the scene's process span and
# the main thread's on-CPU, user and kernel time per frame (Linux /proc), draw calls and video memory. The columns are
# explained in the file's head and in tools/perfgate/README.md ("Census on a desktop").
set -u
root=$(cd "$(dirname "$0")/../.." && pwd)
exp= out=
while getopts "e:o:" o; do
  case $o in e) exp=$OPTARG ;; o) out=$OPTARG ;; *) sed -n 12,23p "$0" >&2; exit 2 ;; esac
done
shift $((OPTIND - 1))
cases=${*:-tria_walk tria_spot mobs42 boss3 slime5 bf_empty}
out=${out:-$root/build/census/$(date -u +%Y%m%dT%H%M%S)}
mkdir -p "$out" && out=$(cd "$out" && pwd) || exit 2

# the data paths, as Settings.cs reads them (environment, res://local.cfg, user://settings.cfg); an export has no local.cfg
cfgval() { [ -f "$1" ] && sed -n "s/^$2 *= *\"\(.*\)\"/\1/p" "$1" | head -1; }
user_cfg=${XDG_DATA_HOME:-$HOME/.local/share}/godot/app_userdata/MS2Godot/settings.cfg
MS2_DATA=${MS2_DATA:-$(cfgval "$root/game/local.cfg" data)}
MS2_DATA=${MS2_DATA:-$(cfgval "$user_cfg" data)}
MS2_NIFXML=${MS2_NIFXML:-$(cfgval "$root/game/local.cfg" nifxml)}
MS2_NIFXML=${MS2_NIFXML:-$(cfgval "$user_cfg" nifxml)}
[ -z "$MS2_NIFXML" ] && [ -f "$root/external/nifxml/nif.xml" ] && MS2_NIFXML=$root/external/nifxml/nif.xml
[ -f "${MS2_DATA:-}/Xml.m2d" ] || { echo "census: no client Data folder (set MS2_DATA; got '${MS2_DATA:-}')" >&2; exit 2; }
[ -f "${MS2_NIFXML:-}" ] || { echo "census: no nif.xml (set MS2_NIFXML)" >&2; exit 2; }
export MS2_DATA MS2_NIFXML

if [ -z "$exp" ]; then
  exp=$root/build/census/export
  godot=${GODOT:-godot-mono}
  preset=$root/game/export_presets.cfg
  mkdir -p "$exp"
  # the census node is a test scene (game/tests/GpuCensus.cs): this export keeps the tests (the presets leave them out) and
  # builds the test hooks in (Ms2TestHooks, game/MS2Godot.csproj); the preset is put back afterwards
  [ -z "${GODOT_TEMPLATE:-}" ] || [ -x "$GODOT_TEMPLATE" ] || { echo "census: GODOT_TEMPLATE is not an executable" >&2; exit 2; }
  git -C "$root" diff --quiet -- game/export_presets.cfg || { echo "census: game/export_presets.cfg has local changes; commit or drop them first" >&2; exit 2; }
  cp "$preset" "$exp/export_presets.cfg.saved" || exit 2
  trap 'cp "$exp/export_presets.cfg.saved" "$preset"' EXIT
  python3 -I - "$preset" "${GODOT_TEMPLATE:-}" <<'PY' || exit 2
import sys
p, tp = sys.argv[1], sys.argv[2]
s = open(p).read()
s = s.replace(", tests/*", "")
if tp:
    s = s.replace("[preset.0.options]\n", f'[preset.0.options]\n\ncustom_template/debug="{tp}"\ncustom_template/release="{tp}"\n', 1)
open(p, "w").write(s)
PY
  # the export writes a .uid file beside every script that has none (about 600): it takes back out the ones it added
  newuids() { git -C "$root" ls-files --others --exclude-standard -- 'game/*.uid' | sort; }
  newuids > "$exp/uids.before"
  echo "census: exporting the release build to $exp (a few minutes)"
  (cd "$root/game" && Ms2TestHooks=true "$godot" --headless --path . --log-file "$exp/export.log" --export-release Linux "$exp/MS2Godot.x86_64" > "$exp/export.out" 2>&1)
  rc=$?
  newuids | comm -13 "$exp/uids.before" - | (cd "$root" && xargs -r -d '\n' rm -f --)
  cp "$exp/export_presets.cfg.saved" "$preset"; trap - EXIT
  [ $rc = 0 ] && [ -x "$exp/MS2Godot.x86_64" ] || { echo "census: export failed (rc $rc, $exp/export.out; no export templates? set GODOT_TEMPLATE)" >&2; exit 2; }
  # a C# build error still exits 0 and leaves the previous export's assemblies in place: the census would measure old code
  ! grep -qa "Failed to build project" "$exp/export.log" || { echo "census: the C# build failed, the export holds the previous assemblies ($exp/export.log)" >&2; exit 2; }
fi
exe=$exp/MS2Godot.x86_64
[ -x "$exe" ] || { echo "census: no $exe" >&2; exit 2; }
grep -qa GpuCensus "$exp"/data_MS2Godot_*/MS2Godot.dll 2>/dev/null || { echo "census: $exp is older than the census (no GpuCensus in its MS2Godot.dll)" >&2; exit 2; }

# the game options of every run: 1280x720 windowed, vsync off, the default quality; the player's own options stay untouched
opts=$out/GameOption.xml
cat > "$opts" <<'XML'
<?xml version="1.0" encoding="utf-8"?>
<ms2>
    <graphic quality="3" resolution="0" fullScreen="2" brightness="1" showFramerate="false" effectStep="3" resolutionWidth="1280" resolutionHeight="720" displayHdr="false" displayShimmer="false" multisamplingIdx="0" shadowLevel="2" vsync="false" showEnchantEffect="true" />
    <option version="21" />
</ms2>
XML

driver=(); [ -n "${CENSUS_DISPLAY_DRIVER:-}" ] && driver=(--display-driver "$CENSUS_DISPLAY_DRIVER")
# Ctrl-C stops the census: the game runs in the terminal's foreground (timeout --foreground) so it gets the interrupt too,
# and the script stops after it instead of starting the next case
trap 'echo "census: interrupted" >&2; exit 130' INT
t0=$SECONDS failed=0
read -r -a census_args <<< "${CENSUS_ARGS:-}"
read -r -a census_user_args <<< "${CENSUS_USER_ARGS:-}"
for c in $cases; do
  field= npcs= walk= fx= pos= rem= crowd= step=220 near=300 radius=250
  case $c in
    tria_walk)  field=02000001_tw_tria walk=1 ;;
    tria_spot)  field=02000001_tw_tria pos=-100,-1025,3001 ;;
    tria_spot2) field=02000001_tw_tria pos=-1025,-100,3001 ;;
    tria_crowd) field=02000001_tw_tria rem=20 ;;
    town50)     field=02000001_tw_tria rem=50 crowd=1 ;;
    town50_far) field=02000001_tw_tria rem=50 crowd=1 radius=2200 ;;
    mobs42)     field=02000290_bf npcs=24000401:12,24000402:10,24000403:10,24000404:10 fx=4 step=200 ;;
    boss3)      field=02200001_dg npcs=23000101:1,23000400:1,21420102:1 step=520 near=500 ;;
    bb10)       field=02200001_dg npcs=23000101:10 step=520 near=500 ;;
    br10)       field=02200001_dg npcs=23000400:10 step=520 near=500 ;;
    bb10_far)   field=02200001_dg npcs=23000101:10 step=520 near=2300 ;;
    br10_far)   field=02200001_dg npcs=23000400:10 step=520 near=2300 ;;
    slime1)     field=02000290_bf npcs=24000405:1 near=500 ;;
    slime5)     field=02000290_bf npcs=24000405:5 step=520 near=500 ;;
    bf_empty)   field=02000290_bf ;;
    dg_empty)   field=02200001_dg ;;
    *) echo "census: unknown case $c" >&2; failed=$((failed + 1)); continue ;;
  esac
  L=$out/$c
  MS2_CENSUS=$c MS2_CENSUS_NPCS=$npcs MS2_CENSUS_WALK=$walk MS2_CENSUS_FX=$fx MS2_CENSUS_REMOTES=$rem MS2_CENSUS_CROWD=$crowd MS2_CENSUS_POS=$pos MS2_CENSUS_STEP=$step \
    MS2_CENSUS_NEAR=$near MS2_CENSUS_RADIUS=$radius MS2_CENSUS_SHOT=$L.png \
    timeout --foreground 600 "$exe" --log-file "$L.log" "${driver[@]}" --rendering-driver vulkan --audio-driver Dummy \
      --resolution 1280x720 --disable-vsync "${census_args[@]}" -- --field $field --options-file "$opts" "${census_user_args[@]}" > "$L.out" 2>&1
  rc=$?
  ts_re='(\[[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3}\] )?'
  if ! grep -q -E "^${ts_re}census-summary $c " "$L.log" 2>/dev/null; then echo "census: $c FAILED rc $rc ($L.log)"; failed=$((failed + 1))
  # the baked remotes' check (MS2_CENSUS_BAKE_CHECK=1) failed: its line says why
  elif grep -q -E "^${ts_re}census-bake-check $c .* FAIL " "$L.log"; then echo "census: $c bake check FAILED: $(grep -E "^${ts_re}census-bake-check $c " "$L.log" | grep -o "FAIL .*")"; failed=$((failed + 1))
  else echo "census: $c done ($((SECONDS - t0)) s)"; fi
done

# the table: one row per case from its census-summary line
{
  echo "# MS2Godot census $(date -u +%Y-%m-%dT%H:%MZ)"
  echo
  echo "- build: $(git -C "$root" rev-parse --short HEAD 2>/dev/null) (export $exp)"
  first=$(ls "$out"/*.log 2>/dev/null | head -1)
  [ -n "$first" ] && sed -n -E 's/^(\[[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3}\] )?census-device [^ ]* /- /p' "$first" | head -1
  echo "- per frame, averaged over 1200 frames after 900 warm-up frames, 1280x720, vsync off; ms unless named."
  echo "- frame: the whole frame (1000/fps). gpu: the GPU's time on the frame (avg / worst 2 s window / worst frame)."
  echo "- render cpu: the render thread's time culling and submitting. span: all nodes' process step (animation, scripts)."
  echo "- main on-cpu: the main thread's time on a core; user + kernel split it (10 ms ticks). Kernel time is mostly the driver's"
  echo "  present and waits. all threads: the whole process. frame - main on-cpu = the main thread waiting (vsync is off)."
  echo
  echo "| case | fps | frame | gpu avg / worst / max | render cpu | span | main on-cpu | main user / kernel | all threads user / kernel | draws | primitives | objects | video MB |"
  echo "|---|---|---|---|---|---|---|---|---|---|---|---|---|"
  for c in $cases; do
    [ -f "$out/$c.log" ] || continue
    awk -v c="$c" '{ sub(/^\[[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3}\] /, "") } $1 == "census-summary" && $2 == c {
      for (i = 3; i < NF; i += 2) v[$i] = $(i + 1)
      printf "| %s | %s | %s | %s / %s / %s | %s | %s | %s | %s / %s | %s / %s | %s | %s | %s | %s |\n", c, v["fps"], v["frame_ms"],
        v["gpu_avg"], v["gpu_worst_window"], v["gpu_max"], v["rcpu"], v["proc_span"], v["main_oncpu"], v["main_user"],
        v["main_kernel"], v["all_user"], v["all_kernel"], v["draws"], v["prims"], v["drawn"], v["vmem"] }' "$out/$c.log"
  done
} > "$out/census.md"
echo "census: $out/census.md ($((SECONDS - t0)) s)"
cat "$out/census.md"
[ $failed = 0 ] || { echo "census: $failed case(s) failed" >&2; exit 1; }
