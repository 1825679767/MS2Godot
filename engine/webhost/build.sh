#!/bin/bash
# Builds ms2-webhost (the optional in-client page renderer, webhost.cpp) against the pinned CEF binary distribution.
#
#   build.sh [--cef-root <extracted cef_binary_..._minimal>] [--work <dir>] [--out <dir>]
#
# Without --cef-root the archive named in cef-pin.txt is downloaded into <work> (default: build/webhost-cef under the
# repository) and checked against its SHA-256 first. The archive and the extracted CEF stay in <work>: only the host
# executable goes to <out> (default: <work>/out). CEF itself is never copied next to it.
set -euo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
root=$(cd "$here/../.." && pwd)
cef_root=
work=$root/build/webhost-cef
out=
while [ $# -gt 0 ]; do
    case "$1" in
        --cef-root) cef_root=$2; shift 2 ;;
        --work) work=$2; shift 2 ;;
        --out) out=$2; shift 2 ;;
        *) echo "build.sh: unknown option $1" >&2; exit 2 ;;
    esac
done
out=${out:-$work/out}
mkdir -p "$work" "$out"

if [ -z "$cef_root" ]; then
    pin=$here/cef-pin.txt
    base=$(awk '$1 == "base" { print $2 }' "$pin")
    read -r sum name < <(awk '$2 == "linux" { print $1, $3 }' "$pin")
    archive=$work/dl/$name
    mkdir -p "$work/dl"
    if [ ! -f "$archive" ] || ! echo "$sum  $archive" | sha256sum -c --status; then
        echo "build.sh: downloading $name"
        curl -fL --retry 3 -o "$archive.part" "$base/${name//+/%2B}"
        mv "$archive.part" "$archive"
    fi
    echo "$sum  $archive" | sha256sum -c --status || { echo "build.sh: $name does not match its SHA-256 in cef-pin.txt" >&2; exit 1; }
    cef_root=$work/x/${name%.tar.bz2}
    if [ ! -f "$cef_root/cmake/FindCEF.cmake" ]; then
        mkdir -p "$work/x"
        tar -xjf "$archive" -C "$work/x" --no-same-owner
    fi
fi

cmake -S "$here" -B "$work/cmake" -G Ninja -DCMAKE_BUILD_TYPE=Release -DCEF_ROOT="$cef_root"
cmake --build "$work/cmake" --target ms2-webhost
install -m 0755 "$work/cmake/ms2-webhost" "$out/ms2-webhost"
strip "$out/ms2-webhost"
echo "build.sh: $out/ms2-webhost"
