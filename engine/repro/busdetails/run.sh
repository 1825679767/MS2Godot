#!/bin/bash
# engine/repro/busdetails/run.sh <Godot source> <out dir>
# Checks that the audio server frees no bus details the mix still reads (engine patch 0057, docs/render-thread.md), without
# building the engine: main.cpp runs the source's own SafeList and AudioServer::_cleanup_lists under the address sanitizer.
# Exit code 0 when clean; without the patch the sanitizer reports a heap-use-after-free.
set -u
src=${1:?usage: run.sh <Godot source> <out dir>}; mkdir -p "$2"; out=$(cd "$2" && pwd)
here=$(cd "$(dirname "$0")" && pwd)
sed -n '/^void AudioServer::_cleanup_lists() {/,/^}/p' "$src/servers/audio/audio_server.cpp" > "$out/cleanup_lists.inc"
[ -s "$out/cleanup_lists.inc" ] || { echo "no _cleanup_lists in $src"; exit 2; }
# the list without its includes of the engine's memory and types, which main.cpp stands in for
sed '/^#include "core\//d' "$src/core/templates/safe_list.h" > "$out/safe_list.h"
"${CXX:-g++}" -std=c++17 -O1 -g -fsanitize=address -pthread -I"$out" "$here/main.cpp" -o "$out/busdetails" || exit 2
"$out/busdetails" "${3:-5}" > "$out/busdetails.txt" 2>&1; rc=$?
grep -m1 "ERROR: AddressSanitizer\|^mixes" "$out/busdetails.txt"
exit $rc
