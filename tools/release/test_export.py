#!/usr/bin/env python3
"""Tests of tools/release/export.sh with a stand-in for the Godot editor (Linux): python3 -I tools/release/test_export.py"""
import os
import re
import shutil
import subprocess
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
# the editor: logs its call, fails the import when told to, and writes what an export of the real one leaves
EDITOR = """#!/bin/sh
eng=$(dirname "$0")
for a in "$@"; do
    case "$a" in
        --import) echo import >> "$eng/calls"; echo "ERROR: Error importing 'res://icon.svg'."; exit "$IMPORT_RC" ;;
        --export-release|--export-debug) echo export >> "$eng/calls"; cp "$(dirname "$0")/../repo/game/export_presets.cfg" "$eng/presets.used" ;;
    esac
    out=$a
done
case "$out" in *.apk) log=1_ExportDebug; gc=stock ;; *) log=1_ExportRelease; gc=Satori ;; esac
mkdir -p "$eng/editor_data/mono/build_logs/$log"
echo "GC: $gc stand-in" > "$eng/editor_data/mono/build_logs/$log/msbuild_log.txt"
echo exe > "$out"
"""
PRESETS = '[preset.0]\n\nname="Linux"\n\n[preset.0.options]\n\ncustom_template/debug=""\ncustom_template/release=""\n'


class ExportTest(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix="export-")
        self.addCleanup(tmp.cleanup)
        self.root, self.eng, self.out = (os.path.join(tmp.name, n) for n in ("repo", "eng", "out"))
        os.makedirs(os.path.join(self.root, "tools", "release"))
        os.makedirs(os.path.join(self.root, "game"))
        os.makedirs(self.eng)
        for n in ("export.sh", "android-preset.cfg"):
            shutil.copy(os.path.join(HERE, n), os.path.join(self.root, "tools", "release"))
        self.presets = os.path.join(self.root, "game", "export_presets.cfg")
        with open(self.presets, "w") as f:
            f.write(PRESETS)
        for a in (["init", "-q"], ["add", "-A"]):
            subprocess.run(["git", "-C", self.root, *a], check=True, capture_output=True)
        editor = os.path.join(self.eng, "godot.linuxbsd.editor.x86_64.mono")
        with open(editor, "w") as f:
            f.write(EDITOR)
        os.chmod(editor, 0o755)
        for n in ("godot.linuxbsd.template_release.x86_64.mono", "android_debug.apk", "._sc_"):
            open(os.path.join(self.eng, n), "w").close()

    def export(self, import_rc, platform="linux"):
        env = {k: v for k, v in os.environ.items() if k not in ("MS2_GC", "MS2_ANDROID_MODE")}
        r = subprocess.run(["bash", os.path.join(self.root, "tools", "release", "export.sh"), platform, self.eng, self.out],
                           capture_output=True, text=True, env={**env, "IMPORT_RC": str(import_rc)})
        with open(os.path.join(self.eng, "calls")) as f:
            calls = f.read().split()
        with open(self.presets) as f:
            self.assertEqual(PRESETS, f.read(), "the export preset is put back")
        return r, calls

    def test_an_export_goes_through(self):
        r, calls = self.export(0)
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        self.assertEqual(["import", "export"], calls)
        self.assertTrue(os.path.isfile(os.path.join(self.out, "MS2Godot.x86_64")))

    def test_a_failed_import_stops_the_export(self):
        for rc in (1, 139):   # an error, a crash
            with self.subTest(rc=rc):
                r, calls = self.export(rc)
                self.assertEqual(1, r.returncode, r.stdout + r.stderr)
                self.assertNotIn("export", calls)
                self.assertIn(f"import failed (rc {rc}", r.stderr)
                self.assertIn("Error importing 'res://icon.svg'", r.stderr)   # the end of its log
                self.assertEqual([], os.listdir(self.out))

    def test_the_android_preset_is_there_for_an_android_export_only(self):
        r, calls = self.export(0, "android")
        self.assertEqual(0, r.returncode, r.stdout + r.stderr)
        self.assertEqual(["import", "export"], calls)
        with open(os.path.join(self.eng, "presets.used")) as f:
            used = f.read()
        self.assertIn('name="Android"', used)
        self.assertIn(f'[preset.2.options]\n\ncustom_template/debug="{self.eng}/android_debug.apk"'.replace("\n\n", "\n"), used)

    def test_the_shared_list_has_desktop_presets_only(self):
        """The editor's Export All is off for everybody who cannot export every preset of the list."""
        with open(os.path.join(HERE, "..", "..", "game", "export_presets.cfg")) as f:
            platforms = re.findall(r'(?m)^platform="(.*)"$', f.read())
        self.assertEqual(["Linux", "Windows Desktop"], platforms)


if __name__ == "__main__":
    unittest.main()
