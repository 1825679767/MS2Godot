#!/bin/bash
# engine/repro/run.sh <godot binary> <txtrace|quit|matstress|handles|compositor|shaderfree|resize|quitpool|nandepth> <safe|separate> <runs> <out dir> [display]
# Runs one repro project <runs> times on an X11 display (default $DISPLAY; Vulkan, Forward+), each run from a fresh
# copy of the project in <out dir>, and prints one line per run plus a total:
#   rc, glyph upload errors (_texture_2d_update / Required size for texture update), quit errors (finalize),
#   material list errors (self_list.h), and "hang" when the run did not end within its timeout. A broken material
#   list makes the render thread log the same errors in an endless loop: once a run's output passes 64 MB it is
#   stopped and counted as a hang (the counts then cover that first 64 MB).
# A run whose engine passes REPRO_MAX_MB (default 8000) resident + swapped is stopped and marked over_memory=1: that is
# not a result for the fault under test. mem.txt in the run's folder has the memory once a second.
# resize needs no GPU: VK_DRIVER_FILES=<lvp_icd.json> runs it on Mesa's software Vulkan, where the fault crashes the process
# only. On an NVIDIA GPU it is a lost device (Xid 13), which other programs on that GPU can notice.
# Mesa can hang in its own swap chain wait there (hang=1), on every engine; see docs/render-thread.md, bug 10.
# handles is a C# project: it needs the .NET build of Godot and the dotnet SDK (it is built once per run, before Godot
# starts), and its run line adds the count of wrong reads from its HANDLES line ("none" when it crashed first).
# nandepth runs on an editor binary (a template takes no --path) and adds the count of sort errors, which does not change rc.
set -u
godot=$1 repro=$2 mode=$3 runs=$4 out=$5 disp=${6:-${DISPLAY:-}}
here=$(cd "$(dirname "$0")" && pwd)
case $repro in txtrace) secs=120 ;; quit) secs=60 ;; matstress) secs=180 ;; handles) secs=300 ;; compositor) secs=120 ;; shaderfree) secs=60 ;; resize) secs=60 ;; quitpool) secs=30 ;; nandepth) secs=120 ;; *) echo "unknown repro $repro" >&2; exit 2 ;; esac
mkdir -p "$out"; out=$(cd "$out" && pwd)
tot_bad=0 tot_glyph=0 tot_fin=0 tot_list=0 tot_hang=0
for i in $(seq 1 "$runs"); do
    p="$out/$repro-$mode-$i"
    mkdir -p "$p/proj"
    if [ "$repro" = handles ]; then
        cp "$here/$repro/project.godot" "$here/$repro/main.tscn" "$here/$repro/Main.cs" "$here/$repro/handles.csproj" "$p/proj/"
        (cd "$p/proj" && dotnet build -nologo -v q > "$p/build.txt" 2>&1) || { echo "run $i dotnet build failed, see $p/build.txt"; exit 1; }
    else
        cp "$here/$repro/project.godot" "$here/$repro/main.tscn" "$here/$repro/main.gd" "$p/proj/"
    fi
    : > "$p/out.txt" # the flood check below reads its size before the backgrounded redirect may have made it
    timeout -s KILL "$secs" env -u WAYLAND_DISPLAY -u DBUS_SESSION_BUS_ADDRESS XDG_SESSION_TYPE=x11 DISPLAY="$disp" \
        "$godot" --display-driver x11 --audio-driver Dummy --resolution 1280x720 --render-thread "$mode" \
        --log-file "$p/godot.log" --path "$p/proj" > "$p/out.txt" 2>&1 &
    tpid=$!
    flood=0 overmem=0
    while kill -0 "$tpid" 2> /dev/null; do
        if [ "$(stat -c %s "$p/out.txt")" -gt 67108864 ]; then
            flood=1
            kill -TERM "$tpid" # timeout passes it on to Godot
            break
        fi
        # memory of the engine (child of timeout), one line a second: seconds, MB resident + swapped
        gpid=$(ps -o pid= --ppid "$tpid" | head -n 1 | tr -d ' ')
        mb=$(awk '/^VmRSS|^VmSwap/{s+=$2} END{print int(s/1024)}' "/proc/${gpid:-0}/status" 2> /dev/null)
        [ -n "$mb" ] && echo "$SECONDS $mb" >> "$p/mem.txt"
        if [ "${mb:-0}" -gt "${REPRO_MAX_MB:-8000}" ]; then
            overmem=1
            kill -TERM "$tpid"
            break
        fi
        sleep 1
    done
    wait "$tpid"
    rc=$?
    if [ $flood = 1 ]; then
        truncate -s 64M "$p/out.txt" "$p/godot.log"
    fi
    glyph=$(grep -c "_texture_2d_update\|Required size for texture update" "$p/out.txt")
    fin=$(grep -c "(finalize) can only be called from the render thread" "$p/out.txt")
    list=$(grep -c "self_list.h" "$p/out.txt")
    hang=$flood; [ $rc = 137 ] && hang=1
    extra=
    if [ "$repro" = handles ]; then
        reads=$(grep -o "HANDLES .*" "$p/out.txt" | grep -o "wrong=[0-9]* cast_errors=[0-9]*")
        extra=" reads=${reads:-none}"
    fi
    [ "$repro" = nandepth ] && extra=" sort_errors=$(grep -c "bad comparison function" "$p/out.txt")"
    echo "run $i rc=$rc glyph_errors=$glyph finalize_errors=$fin list_errors=$list hang=$hang over_memory=$overmem peak_mb=$(sort -k2 -n "$p/mem.txt" 2> /dev/null | tail -n 1 | cut -d" " -f2)$extra"
    [ $rc = 0 ] || tot_bad=$((tot_bad + 1))
    tot_glyph=$((tot_glyph + glyph)) tot_fin=$((tot_fin + fin)) tot_list=$((tot_list + list)) tot_hang=$((tot_hang + hang))
done
echo "TOTAL $repro $mode runs=$runs nonzero_rc=$tot_bad glyph_errors=$tot_glyph finalize_errors=$tot_fin list_errors=$tot_list hangs=$tot_hang"
