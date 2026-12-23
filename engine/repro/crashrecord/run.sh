#!/bin/bash
# engine/repro/crashrecord/run.sh <Godot source with the patches> <out dir>
# Checks the release engine's crash record on Linux (engine patch 0051, docs/render-thread.md) without building the engine:
# each case of main.cpp dies on the main thread and on another one, with the exit code it has without the handler, and
# leaves a whole record with the stack up to the start of the thread. Prints one line per case; exit code 1 when one fails.
# The Windows one is compiled the same way with a MinGW-w64 (crash_record_windows.cpp) and run by hand.
# The records stay in <out dir>, for engine/crash-names.py <record> <out dir>/crashrecord.
set -u
src=${1:?usage: run.sh <Godot source> <out dir>}; mkdir -p "$2"; out=$(cd "$2" && pwd)
here=$(cd "$(dirname "$0")" && pwd)
ulimit -c 0
"${CXX:-g++}" -std=c++17 -O2 -g -Wall -Wextra -Wno-infinite-recursion -pthread -I"$src" -I"$src/platform/linuxbsd" \
    "$here/main.cpp" "$src/platform/linuxbsd/crash_record_linuxbsd.cpp" -o "$out/crashrecord" || exit 2
failed=0
cd "$out" || exit 2
for c in fault text aligned library other null_call divide illegal breakpoint abort double_free overflow throw smashed sent many; do
    for thread in "" thread; do
        (NOREC=1 exec "$out/crashrecord" "$out" $c $thread) > /dev/null 2>&1; want=$?
        "$out/crashrecord" "$out" $c $thread > "$out/$c$thread.out" 2>&1 & pid=$!
        wait $pid 2> /dev/null; rc=$?
        record="$out/$c$thread.txt"; mv "$out/crash-$pid.txt" "$record" 2> /dev/null || : > "$record"
        frames=$(grep -c '^   #' "$record"); bad=""
        [ $rc = $want ] || bad="$bad, exit code $want without the handler"
        [ "$(tail -n 1 "$record")" = "End of the record" ] || bad="$bad, no whole record"
        [ "$frames" -ge 3 ] || bad="$bad, no stack"
        [ $c = smashed ] || ! grep -q "not complete" "$record" || bad="$bad, stack not complete"
        [ $c != other ] || grep -q "^   #0 .*(other.dll + 0x44)$" "$record" || bad="$bad, wrong place in the library"
        [ $c != text ] || ! grep -qi 4142434445464748 "$record" || bad="$bad, text in the record"
        [ -z "$bad" ] || failed=1
        echo "$c ${thread:-main}: rc=$rc frames=$frames ${bad:+FAIL${bad#,}}"
    done
done 2> /dev/null
"$out/crashrecord" "$out" threads && echo "20000 threads: ok" || failed=1
exit $failed
