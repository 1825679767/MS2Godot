#!/bin/bash
# engine/repro/crashrecord/run-windows.sh <Godot source with the patches> <out dir>
# The Windows part of run.sh's check (windows.cpp): built with a MinGW-w64 (CXX) and run with Wine (WINE, WINEPREFIX: use one
# of its own). Prints one line per case; exit code 1 when one fails.
set -u
src=${1:?usage: run-windows.sh <Godot source> <out dir>}; mkdir -p "$2"; out=$(cd "$2" && pwd)
here=$(cd "$(dirname "$0")" && pwd)
cxx=${CXX:-x86_64-w64-mingw32-g++}
"$cxx" -O2 -shared "$here/library.cpp" -static -o "$out/crashrecord-library.dll" || exit 2
"$cxx" -std=c++17 -O2 -g -Wall -Wextra -Wno-cast-function-type -DUNICODE -D_UNICODE -fno-exceptions -municode -I"$src" -I"$src/platform/windows" \
    "$here/windows.cpp" "$src/platform/windows/crash_record_windows.cpp" -static -Wl,--build-id -o "$out/crashrecord.exe" || exit 2
cd "$out" || exit 2
failed=0
for c in taken taken_below taken_csharp taken_library taken_lost while_taken below; do
    mkdir -p "$c"; for f in "$c"/crash-*.txt; do [ -f "$f" ] && rm "$f"; done
    start=$(date +%s%N)
    text=$(WINEDEBUG=${WINEDEBUG:--all} WINEDLLOVERRIDES="winedbg.exe=d;mscoree=;mshtml=" timeout 60 "${WINE:-wine}" crashrecord.exe "$c" "$c" 2> /dev/null); rc=$?
    ms=$((($(date +%s%N) - start) / 1000000)); bad=""
    case $c in
        taken*) [ $rc = 0 ] && [ "${text#ok}" != "$text" ] || bad="the program did not go on as without the record" ;;
        *) [ $rc != 0 ] || bad="no crash"
           for f in "$c"/crash-*.txt; do [ -f "$f" ] && [ "$(tail -n 1 "$f" | tr -d '\r')" = "End of the record" ] || bad="no whole record"; done
           [ $ms -lt 5000 ] || bad="$bad, too slow" ;;
    esac
    [ -z "$bad" ] || failed=1
    echo "$c: rc=$rc ${ms} ms ${text//$'\r'/} ${bad:+FAIL $bad}"
done
exit $failed
