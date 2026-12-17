#!/bin/bash
# Publishes the client archives of one commit as a GitHub pre-release (the release job of .github/workflows/client.yml):
#
#   tools/release/publish.sh <dist dir>
#
# <dist dir> holds MS2Godot-<short sha>-linux-x86_64.tar.xz, MS2Godot-<short sha>-windows-x86_64.zip and, per platform,
# gc-<platform>.txt (satori or stock: the GC the export ran with). The release is client-<short sha> on that commit,
# a pre-release that is never marked Latest: the engine release named in engine/release.txt stays Latest (it is put
# back when GitHub moved the mark). The assets are the two archives and SHA256SUMS.txt. The notes list the commits
# since the previous client pre-release. Only the newest 5 client-* pre-releases are kept: older ones are deleted with
# their tags. Other releases (engine-*, satori-*) are never changed, except that the engine release named in
# engine/release.txt gets the Latest mark back.
#
# Environment: SHA (the full commit), GITHUB_REPOSITORY (owner/name), GH_TOKEN. DRY_RUN=1 writes the notes and prints
# the gh commands that would change anything, without running them. Run from the repository (it reads git history).
set -euo pipefail
dist=$(cd "${1:?usage: tools/release/publish.sh <dist dir>}" && pwd)
repo=${GITHUB_REPOSITORY:?GITHUB_REPOSITORY (owner/name)}
sha=${SHA:?SHA (the full commit)}
root=$(cd "$(dirname "$0")/../.." && pwd)
short=${sha:0:9}
tag=client-$short
keep=5
engine_tag=$(awk '$1 == "tag" { print $2 }' "$root/engine/release.txt")
engine_ver=${engine_tag#engine-}; engine_ver=${engine_ver%-ms*}    # engine-4.8-stable-ms1 -> 4.8-stable
[[ "$sha" =~ ^[0-9a-f]{40}$ ]] || { echo "publish.sh: SHA must be a full commit id: $sha" >&2; exit 2; }
[[ "$engine_tag" =~ ^engine- ]] || { echo "publish.sh: engine/release.txt names no engine tag" >&2; exit 2; }
change() { if [ "${DRY_RUN:-}" = 1 ]; then printf 'dry-run:'; printf ' %q' "$@"; echo; else "$@"; fi; }

archives=("MS2Godot-$short-linux-x86_64.tar.xz" "MS2Godot-$short-windows-x86_64.zip")
for a in "${archives[@]}"; do [ -f "$dist/$a" ] || { echo "publish.sh: $dist/$a missing" >&2; exit 1; }; done
if gh release view "$tag" --repo "$repo" > /dev/null 2>&1; then
    echo "publish.sh: $tag is already published"
    exit 0
fi
(cd "$dist" && sha256sum "${archives[@]}" > SHA256SUMS.txt && cat SHA256SUMS.txt)

# the previous client pre-release: the newest client-* release whose commit comes before this one
releases=$(gh release list --repo "$repo" --limit 200 --json tagName,createdAt \
    --jq '[.[] | select(.tagName | test("^client-[0-9a-f]{7,40}$"))] | sort_by(.createdAt) | reverse | .[].tagName')
prev=
for t in $releases; do
    c=$(gh api "repos/$repo/commits/$t" --jq .sha 2> /dev/null) || continue
    git -C "$root" cat-file -e "$c^{commit}" 2> /dev/null || git -C "$root" fetch -q origin "$c" 2> /dev/null || continue
    if [ "$c" != "$sha" ] && git -C "$root" merge-base --is-ancestor "$c" "$sha"; then prev=$t; prev_sha=$c; break; fi
done

gc_line() {
    local l w
    l=$(cat "$dist/gc-linux.txt" 2> /dev/null || echo satori)
    w=$(cat "$dist/gc-windows.txt" 2> /dev/null || echo satori)
    if [ "$l" = satori ] && [ "$w" = satori ]; then
        echo "Both builds run on the Satori garbage collector. The GC is chosen when a build is made: these builds have no switch to the stock .NET GC, and no stock-GC build is published. Build from source with \`MS2_GC=stock\` for one ([docs/satori-gc.md](https://github.com/$repo/blob/$sha/docs/satori-gc.md))."
    else
        echo "GC: Linux build $l, Windows build $w. The Satori GC files could not be fetched for the stock build; the GC is chosen when a build is made ([docs/satori-gc.md](https://github.com/$repo/blob/$sha/docs/satori-gc.md))."
    fi
}

notes=$dist/notes.md
{
    echo "Test build of the MS2Godot client at commit [$short](https://github.com/$repo/commit/$sha). It is a pre-release: expect bugs."
    echo
    echo "**It needs your own KMS2 or GMS2 game install.** The archives hold no game files."
    echo
    echo "Unpack the archive for your system and start \`MS2Godot.x86_64\` (Linux) or \`MS2Godot.exe\` (Windows). On the first run a setup screen asks for the client's \`Data\` folder (the one that holds \`Xml.m2d\`) and saves it to \`settings.cfg\` in the game's user folder (\`~/.local/share/godot/app_userdata/MS2Godot\` on Linux, \`%APPDATA%\\Godot\\app_userdata\\MS2Godot\` on Windows). niftools \`nif.xml\` is bundled in the \`nifxml/\` folder next to the executable. The environment variables \`MS2_DATA\` (the Data folder) and \`MS2_NIFXML\` (a different nif.xml file) override them."
    echo
    echo "KMS2 data plays on the [riyukuro/Maple2](https://github.com/riyukuro/Maple2) kms2525 fork, GMS2 data on upstream Maple2."
    echo
    gc_line
    echo
    echo "Engine: Godot $engine_ver with our patches (release [$engine_tag](https://github.com/$repo/releases/tag/$engine_tag)). Check the downloads against SHA256SUMS.txt. Licences: LICENSE.txt and THIRD-PARTY-NOTICES.txt in each archive."
    echo
    if [ -n "$prev" ]; then
        n=$(git -C "$root" rev-list --count --no-merges "$prev_sha..$sha")
        echo "## Changes since $prev ($n commits)"
        echo
        git -C "$root" log --no-merges --max-count=150 --format='- %h %s' "$prev_sha..$sha"
        [ "$n" -le 150 ] || echo "- ... and $((n - 150)) more: [full list](https://github.com/$repo/compare/$prev_sha...$sha)"
    else
        echo "## Latest changes"
        echo
        echo "The first client pre-release; its 30 newest commits:"
        echo
        git -C "$root" log --no-merges --format='- %h %s' -n 30 "$sha"
    fi
} > "$notes"
echo "publish.sh: notes in $notes ($(wc -l < "$notes") lines)"

change gh release create "$tag" --repo "$repo" --target "$sha" --prerelease --latest=false \
    --title "MS2Godot client $short (test build)" --notes-file "$notes" \
    "$dist/${archives[0]}" "$dist/${archives[1]}" "$dist/SHA256SUMS.txt"

# the engine release stays Latest
latest=$(gh api "repos/$repo/releases/latest" --jq .tag_name 2> /dev/null || true)
if [ "$latest" != "$engine_tag" ]; then
    echo "publish.sh: Latest is '$latest': marking $engine_tag Latest again"
    change gh release edit "$engine_tag" --repo "$repo" --latest
fi

# keep the newest $keep client pre-releases (this one included)
old=$(gh release list --repo "$repo" --limit 200 --json tagName,createdAt,isPrerelease \
    --jq '[.[] | select(.isPrerelease and (.tagName | test("^client-[0-9a-f]{7,40}$")))] | sort_by(.createdAt) | reverse | .[].tagName' \
    | grep -vx "$tag" | tail -n +"$keep" || true)
for t in $old; do
    [[ "$t" =~ ^client-[0-9a-f]{7,40}$ ]] || continue
    echo "publish.sh: removing the old pre-release $t"
    change gh release delete "$t" --repo "$repo" --cleanup-tag --yes
done
echo "publish.sh: published $tag"
