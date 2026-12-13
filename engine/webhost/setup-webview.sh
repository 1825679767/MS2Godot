#!/bin/bash
# One-command setup of the optional in-client web pages (the game's web browser, notice and visitors book windows).
#
#   setup-webview.sh
#   setup-webview.sh --uninstall
#
# Without this, every web page the game opens goes to your system browser; nothing else changes. With it, the pages show
# inside the game's windows, drawn by the page renderer that comes with the game (ms2-webhost, next to this script) over
# the Chromium Embedded Framework (CEF), which this script downloads. Linux only.
#
# What it does, in this order, and it stops at the first thing that is not right:
#   1. checks that this system lets a program make a user namespace: Chromium's sandbox needs it, and the game never runs
#      pages without the sandbox (no setuid helper is installed either). Nothing is downloaded when it is blocked;
#   2. downloads the CEF build the page renderer was made for (about 330 MB, from the CEF project's download server,
#      the address in cef-pin.txt) and checks it against the SHA-256 in cef-pin.txt;
#   3. installs its run-time files (no chrome-sandbox) into <user data>/cef/<version>; the debug information is stripped
#      from libcef.so when the strip tool is installed (about 1.5 GB without it, about 250 MB with it).
# Running it again is safe: an archive that is already downloaded and matches its SHA-256 is not fetched again.
# --uninstall removes the CEF folders this script made, the download, and the page cache (cookies and site data).
# CEF and Chromium come under their own licences (BSD-style and others): LICENSE.txt and CREDITS.html in the install folder.
#
# User data: the game's user folder (~/.local/share/godot/app_userdata/MS2Godot).
#
# Test hooks (the self-test, tools/release/test_setup_webview.py; not for players): MS2_SETUP_BASE_URL (where the pinned
# archive is fetched from), MS2_SETUP_PIN (the pin file), MS2_SETUP_DATA_DIR (the user folder),
# MS2_SETUP_SKIP_SANDBOX_CHECK=1, MS2_SETUP_NO_USERNS=1 (act as if user namespaces were blocked).
set -uo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
uninstall=0
while [ $# -gt 0 ]; do
    case "$1" in
        --uninstall) uninstall=1; shift ;;
        -h|--help) sed -n '2,/^set -uo/p' "$0" | sed '$d' | sed 's/^# \{0,1\}//'; exit 0 ;;
        *) echo "setup-webview: unknown option $1 (try --help)" >&2; exit 2 ;;
    esac
done

die() { echo "setup-webview: $*" >&2; exit 1; }
marker=.made-by-setup-webview

# --- where things are ------------------------------------------------------------------------------------------------
if [ -n "${MS2_SETUP_DATA_DIR:-}" ]; then
    data=$MS2_SETUP_DATA_DIR
else
    data=${XDG_DATA_HOME:-$HOME/.local/share}/godot/app_userdata/MS2Godot
fi
cefdir=$data/cef
pin=${MS2_SETUP_PIN:-$here/cef-pin.txt}

# --- uninstall -------------------------------------------------------------------------------------------------------
if [ "$uninstall" = 1 ]; then
    removed=0
    if [ -d "$cefdir" ]; then
        for d in "$cefdir"/*/ "$cefdir"/.*.new/; do
            d=${d%/}
            [ -f "$d/$marker" ] || continue
            rm -rf -- "$d" && echo "removed $d" && removed=1
        done
        for d in "$cefdir/dl" "$cefdir/cache"; do
            [ -d "$d" ] || continue
            rm -rf -- "$d" && echo "removed $d" && removed=1
        done
        rmdir -- "$cefdir" 2>/dev/null && echo "removed $cefdir"
    fi
    if [ "$removed" = 1 ]; then echo "Uninstalled. Web pages open in your system browser again."
    else echo "Nothing to remove: this script has not installed anything for this user."; fi
    exit 0
fi

[ "$(uname -s)" = Linux ] || die "the in-client web pages are for Linux only; on this system every page opens in your system browser."
[ -f "$pin" ] || die "no $pin: run this from the game's webview folder"
base=${MS2_SETUP_BASE_URL:-$(awk '$1 == "base" { print $2 }' "$pin")}
version=$(awk '$1 == "version" { print $2 }' "$pin")
read -r sum name < <(awk '$2 == "linux" { print $1, $3 }' "$pin")
[ -n "$base" ] && [ -n "$version" ] && [ -n "${sum:-}" ] && [ -n "${name:-}" ] || die "$pin has no base, version or linux archive line"
case "$version$name" in */*|*..*) die "$pin: a version or archive name with a path in it" ;; esac
dest=$cefdir/$version

# --- 1. sandbox ------------------------------------------------------------------------------------------------------
if [ "${MS2_SETUP_SKIP_SANDBOX_CHECK:-0}" != 1 ]; then
    userns=1
    if [ "${MS2_SETUP_NO_USERNS:-0}" = 1 ]; then userns=0
    # a user namespace with root in it that can make a mount namespace: what the sandbox does first (an AppArmor
    # restriction lets the user namespace be made but takes its capabilities away, so the mount fails)
    elif command -v unshare >/dev/null 2>&1; then unshare --user --map-root-user --mount true >/dev/null 2>&1 || userns=0
    elif [ "$(cat /proc/sys/kernel/unprivileged_userns_clone 2>/dev/null || echo 1)" = 0 ]; then userns=0
    fi
    if [ "$userns" != 1 ]; then
        hint=
        if [ "$(cat /proc/sys/kernel/apparmor_restrict_unprivileged_userns 2>/dev/null || echo 0)" = 1 ]; then
            hint=" (AppArmor's kernel.apparmor_restrict_unprivileged_userns is on, as on recent Ubuntu)"
        fi
        die "this system does not let programs make user namespaces$hint. Chromium's sandbox needs them, and the game does not show web pages without the sandbox. Nothing was downloaded; pages keep opening in your system browser."
    fi
fi

# --- 2. download -----------------------------------------------------------------------------------------------------
mkdir -p "$cefdir/dl" || die "cannot make $cefdir/dl"
archive=$cefdir/dl/$name
if [ -f "$archive" ] && [ "$(sha256sum "$archive" | cut -d' ' -f1)" = "$sum" ]; then
    echo "already downloaded: $name"
else
    url=$base/${name//+/%2B}
    echo "downloading $name"
    if command -v curl >/dev/null 2>&1; then
        curl -fL --retry 2 --progress-bar -o "$archive.part" "$url" || { rm -f -- "$archive.part"; die "download failed: $url"; }
    elif command -v wget >/dev/null 2>&1; then
        wget -q --show-progress -O "$archive.part" "$url" || { rm -f -- "$archive.part"; die "download failed: $url"; }
    else
        die "neither curl nor wget is installed"
    fi
    got=$(sha256sum "$archive.part" | cut -d' ' -f1)
    if [ "$got" != "$sum" ]; then
        rm -f -- "$archive.part"
        die "SHA-256 of $name does not match the pinned value (got $got, expected $sum). Nothing was installed: report this to the MS2Godot project."
    fi
    mv -f -- "$archive.part" "$archive"
fi

# --- 3. install ------------------------------------------------------------------------------------------------------
top=${name%.tar.bz2}
new=$cefdir/.$version.new
rm -rf -- "$new"
mkdir -p "$new/x" || die "cannot make $new"
touch "$new/$marker"
echo "unpacking..."
# only the run-time folders and the licence files; GNU tar drops leading slashes and refuses ".." members
tar -xjf "$archive" -C "$new/x" --no-same-owner --no-same-permissions \
    "$top/Release" "$top/Resources" "$top/LICENSE.txt" "$top/CREDITS.html" || { rm -rf -- "$new"; die "cannot unpack $name"; }
src=$new/x/$top
[ -f "$src/Release/libcef.so" ] || { rm -rf -- "$new"; die "$name has no Release/libcef.so"; }
for f in "$src/Release"/* "$src/Resources"/* "$src/LICENSE.txt" "$src/CREDITS.html"; do
    [ "$(basename "$f")" = chrome-sandbox ] && continue   # the setuid sandbox helper is never installed
    [ -L "$f" ] && continue
    mv -- "$f" "$new/" || { rm -rf -- "$new"; die "cannot move $(basename "$f") into $new"; }
done
rm -rf -- "$new/x"
find "$new" -type l -delete   # nothing in the run-time files is a link; one would point outside the folder
chmod -R u+rwX,go+rX,go-w "$new" 2>/dev/null
chmod 0755 "$new/libcef.so"
if command -v strip >/dev/null 2>&1; then
    echo "stripping the debug information from libcef.so..."
    strip --strip-debug "$new/libcef.so" || echo "setup-webview: strip failed; libcef.so is kept as downloaded"
fi
if [ -d "$dest" ]; then
    [ -f "$dest/$marker" ] || { rm -rf -- "$new"; die "$dest is there and was not made by this script; move it away and run this again"; }
    rm -rf -- "$dest" || die "cannot replace $dest"
fi
mv -- "$new" "$dest" || die "cannot move $new to $dest"
cat <<EOF

Installed CEF $version into $dest.

Start the game: its log ($data/logs/godot.log) has the line
    web: in-client pages through the page renderer (CEF $version)
and the web browser, notice and visitors book windows show their pages. Pages of other sites still open in your system
browser. If the page renderer cannot start (no sandbox, a crash), the game says so in the log and goes back to the system
browser.

To remove it: run this script again with --uninstall.
EOF
