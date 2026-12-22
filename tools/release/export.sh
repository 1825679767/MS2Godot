#!/bin/bash
# Exports the game for one platform with the engine release (engine/fetch.sh), as the client workflow does:
#
#   tools/release/export.sh <linux|windows|android> <engine dir> <out dir> [log dir]
#
# <engine dir> is what engine/fetch.sh unpacked (editor, release template, GodotSharp, ._sc_). The export preset of the
# platform gets the release template for the run (game/export_presets.cfg is put back afterwards), the editor imports
# the project and exports the release build into <out dir>, which must be empty or missing. The logs (Godot's, and the
# MSBuild log of the C# publish) go to <log dir> (default: <out dir>.logs). Fails when the import or the C# build failed, when
# the executable is missing, or when the publish did not name the GC asked for (Satori unless MS2_GC=stock; docs/satori-gc.md).
# Run the Windows export on Windows (Git Bash): the per-install UI code compiler the export ships (crossgen2/) is the
# one of the machine that exports.
#
# Android (a pilot, not a release): <engine dir> holds the Linux editor and the Android .NET templates built from the patched
# engine (android_debug.apk, android_release.apk: scons platform=android module_mono_enabled=yes for arm64 and x86_64, then
# gradle generateGodotMonoTemplates); its editor_data/editor_settings-4.8.tres names the Android SDK, the JDK 17 and the debug
# keystore. The preset is tools/release/android-preset.cfg, added for the run. MS2_ANDROID_MODE=debug (default) signs with the debug keystore and keeps the test hooks; release needs the
# GODOT_ANDROID_KEYSTORE_RELEASE_* variables. The game data is never in the APK (Settings.cs: the app's external files folder).
#
# Environment: MS2_GC, MS2_SATORI_DIR (the Satori files, engine/satori/fetch.sh), passed on to the publish; MS2_ANDROID_MODE.
set -uo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
platform=${1:?usage: export.sh <linux|windows|android> <engine dir> <out dir> [log dir]}
mode=release
eng=$(cd "${2:?engine dir}" && pwd) || exit 2
out=${3:?out dir}
logs=${4:-$out.logs}
case "$platform" in
    linux) preset=Linux; section=preset.0; editor=godot.linuxbsd.editor.x86_64.mono; template=godot.linuxbsd.template_release.x86_64.mono; exe=MS2Godot.x86_64 ;;
    windows) preset=Windows; section=preset.1; editor=godot.windows.editor.x86_64.mono.console.exe; template=godot.windows.template_release.x86_64.mono.exe; exe=MS2Godot.exe ;;
    android) mode=${MS2_ANDROID_MODE:-debug}; [ "$mode" = debug ] || [ "$mode" = release ] || { echo "export.sh: MS2_ANDROID_MODE is debug or release" >&2; exit 2; }
        preset=Android; section=preset.2; editor=godot.linuxbsd.editor.x86_64.mono; template=android_$mode.apk; exe=MS2Godot.apk ;;
    *) echo "export.sh: unknown platform $platform" >&2; exit 2 ;;
esac
[ -x "$eng/$editor" ] && [ -f "$eng/$template" ] || { echo "export.sh: no $editor / $template in $eng (engine/fetch.sh)" >&2; exit 2; }
[ -f "$eng/._sc_" ] || { echo "export.sh: $eng/._sc_ missing: the editor would write to the user's Godot folder" >&2; exit 2; }
mkdir -p "$out" "$logs" || exit 2
out=$(cd "$out" && pwd); logs=$(cd "$logs" && pwd)
[ -z "$(ls -A "$out")" ] || { echo "export.sh: $out is not empty" >&2; exit 2; }
# Godot on Windows takes mixed paths (C:/...), not Git Bash ones (/c/...)
native() { if command -v cygpath > /dev/null; then cygpath -m "$1"; else printf '%s\n' "$1"; fi; }

presets=$root/game/export_presets.cfg
git -C "$root" diff --quiet -- game/export_presets.cfg || { echo "export.sh: game/export_presets.cfg has local changes; commit or drop them first" >&2; exit 2; }
cp "$presets" "$logs/export_presets.cfg.saved" || exit 2
# the export writes a .uid file beside every script that has none: the ones it adds are taken back out
newuids() { git -C "$root" ls-files --others --exclude-standard -- 'game/*.uid' | sort; }
newuids > "$logs/uids.before"
restore() {
    cp "$logs/export_presets.cfg.saved" "$presets"
    newuids | comm -13 "$logs/uids.before" - | (cd "$root" && xargs -r -d '\n' rm -f --)
}
trap restore EXIT
# Python: python3, or python where only that answers (the Windows runner)
py=python3; "$py" -c '' 2> /dev/null || py=python
# the Android preset is not in the shared list: there it turns off the editor's Export All for everyone without the Android SDK
[ "$platform" != android ] || { echo; grep -v '^;' "$root/tools/release/android-preset.cfg"; } >> "$presets" || exit 2
"$py" -I - "$presets" "[$section.options]" "$(native "$eng/$template")" <<'PY' || exit 2
import re, sys
path, head, tp = sys.argv[1:4]
s = open(path, newline="").read()
i = s.index(head + "\n") + len(head) + 1
j = s.find("\n[", i)
j = len(s) if j < 0 else j + 1
body = re.sub(r'(?m)^custom_template/(debug|release)=.*\n', "", s[i:j])
s = s[:i] + f'custom_template/debug="{tp}"\ncustom_template/release="{tp}"\n' + body + s[j:]
open(path, "w", newline="").write(s)
PY

godot=("$eng/$editor" --headless --path "$(native "$root/game")")
echo "export.sh: importing the project"
"${godot[@]}" --log-file "$(native "$logs/import.log")" --import > "$logs/import.out" 2>&1
rc=$?
echo "export.sh: import rc $rc"
# an export after a failed import leaves out what was not imported, and can still exit 0
[ "$rc" = 0 ] || { echo "export.sh: import failed (rc $rc; $logs/import.out)" >&2; tail -n 30 "$logs/import.out" >&2; exit 1; }
echo "export.sh: exporting $preset ($mode) to $out"
"${godot[@]}" --log-file "$(native "$logs/export.log")" --export-$mode "$preset" "$(native "$out/$exe")" > "$logs/export.out" 2>&1
rc=$?
[ "$mode" = debug ] && conf=ExportDebug || conf=ExportRelease
bl=$(ls -td "$eng"/editor_data/mono/build_logs/*"$conf"* 2> /dev/null | head -1)
[ -n "$bl" ] && cp "$bl/msbuild_log.txt" "$logs/msbuild_log.txt"
[ "$rc" = 0 ] && [ -f "$out/$exe" ] || { echo "export.sh: export failed (rc $rc; $logs/export.out)" >&2; tail -n 30 "$logs/export.out" >&2; exit 1; }
# a C# build error can still exit 0
! grep -qa "Failed to build project" "$logs/export.log" "$logs/export.out" || { echo "export.sh: the C# build failed ($logs/export.log)" >&2; exit 1; }
[ -f "$logs/msbuild_log.txt" ] || { echo "export.sh: no MSBuild log under $eng/editor_data/mono/build_logs" >&2; exit 1; }
# Satori is desktop only: the Android publish always names the stock runtime
case "$platform:${MS2_GC:-}" in android:*|*:stock) want="GC: stock " ;; *) want="GC: Satori " ;; esac
grep -a "GC: " "$logs/msbuild_log.txt" | head -1
grep -qa "$want" "$logs/msbuild_log.txt" || { echo "export.sh: the publish did not name '$want' ($logs/msbuild_log.txt)" >&2; exit 1; }
echo "export.sh: done: $out"
