#!/usr/bin/env python3
"""Tests of tools/release/package-check.py on small fake exports: python3 tools/release/test_package_check.py"""
import hashlib
import importlib.util
import io
import json
import os
import re
import struct
import subprocess
import sys
import tarfile
import tempfile
import unittest
import zipfile
from contextlib import redirect_stdout

sys.dont_write_bytecode = True
_spec = importlib.util.spec_from_file_location("package_check", os.path.join(os.path.dirname(__file__), "package-check.py"))
pc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(pc)

PE = b"MZ" + b"\0" * 62
ELF = b"\x7fELF" + b"\0" * 60
REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
with open(os.path.join(REPO, "external", "nifxml", "nif.xml"), "rb") as _f:
    REAL_NIFXML = _f.read().replace(b"\r\n", b"\n")
with open(os.path.join(REPO, "external", "nifxml", "LICENSE"), "rb") as _f:
    REAL_NIFXML_LICENSE = _f.read().replace(b"\r\n", b"\n")
# the notices every package needs (a stub: the phrases the check looks for)
NIFXML_NOTICE_BYTES = ("\n".join(pc.NIFXML_NOTICE + [n for part in (*pc.LINKED_NOTICE.values(), *pc.LINKED_NOTICE_WINDOWS.values())
                                                    for n in part]) + "\n").encode("utf-8")


def pck(files, version=3):
    """A Godot pack (format 3 or 4) holding {path: bytes}."""
    names = list(files)
    blob, offs = b"", []
    for n in names:
        offs.append(len(blob))
        blob += files[n]
    header_len = 4 + 4 * 5 + 8 + 8 + 16 * 4
    d = struct.pack("<I", len(names))
    for n, o in zip(names, offs):
        p = ("res://" + n).encode()
        p += b"\0" * (-len(p) % 4)
        d += struct.pack("<I", len(p)) + p + struct.pack("<QQ", o, len(files[n])) + b"\0" * 16 + struct.pack("<I", 0)
    file_base = header_len
    dir_offset = header_len + len(blob)
    head = b"GDPC" + struct.pack("<5I", version, 4, 8, 0, 2) + struct.pack("<QQ", file_base, dir_offset) + b"\0" * 64
    return head + blob + d


GOOD_PCK = {"project.binary": b"ECFG\0\0\0\0", "scripts/Main.cs": b"\n", "scenes/main.tscn.remap": b"[remap]\n",
            ".godot/exported/1/export-0-main.scn": b"RSCC\0\0\0\0"}


def deps(names):
    """An MS2Godot.deps.json naming the given .NET folder files (<culture>/<name> for satellites)."""
    lib = {"runtime": {}, "native": {}, "resources": {}}
    for n in names:
        if "/" in n:
            lib["resources"][f"lib/net10.0/{n}"] = {"locale": n.split("/")[0]}
        elif n.endswith(".dll"):
            lib["runtime"][f"lib/net10.0/{n}"] = {}
        else:
            lib["native"][f"runtimes/any/native/{n}"] = {}
    return json.dumps({"targets": {".NETCoreApp,Version=v10.0/any": {"MS2Godot/1.0.0": lib}}}).encode()


def export(root, platform="linux", extra=None, pck_files=None, package=False):
    """Writes a minimal export of <platform> under root, plus {relative path: bytes} of extra. The deps.json names the
    .NET folder files of the base export, not those of extra."""
    d = pc.DATA_DIR[platform]
    files = {**{f"{d}/{n}": b"{}" if n.endswith(".json") else PE for n in pc.OURS}, f"{d}/System.Private.CoreLib.dll": PE,
             "MS2Godot.pck": pck(GOOD_PCK if pck_files is None else pck_files)}
    if platform == "linux":
        files.update({"MS2Godot.x86_64": ELF, f"{d}/libcoreclr.so": ELF, f"{d}/crossgen2/crossgen2": ELF,
                      f"{d}/crossgen2/libjitinterface_x64.so": ELF, f"{d}/crossgen2/libclrjit_unix_x64_x64.so": ELF})
    else:
        files.update({"MS2Godot.exe": PE, "MS2Godot.console.exe": PE, f"{d}/coreclr.dll": PE,
                      f"{d}/crossgen2/crossgen2.exe": PE, f"{d}/crossgen2/jitinterface_x64.dll": PE,
                      f"{d}/crossgen2/clrjit_win_x64_x64.dll": PE})
    files[f"{d}/cs/Microsoft.CodeAnalysis.resources.dll"] = PE
    files[f"{d}/MS2Godot.deps.json"] = deps(
        [p[len(d) + 1:] for p in files if p.startswith(d + "/") and "/crossgen2/" not in p and not p.endswith(".json")
         and not p.endswith("/" + pc.COMPOSITE)])
    if package:
        files.update({n: b"text\n" for n in pc.LICENCES})
        files["THIRD-PARTY-NOTICES.txt"] = NIFXML_NOTICE_BYTES
        files.update({f"{pc.DENOISER_DIR}/{n}": b"our file\n" for n in pc.DENOISER_SETUP})
        files[pc.NIFXML_FILE] = REAL_NIFXML
        files[pc.NIFXML_LICENSE] = REAL_NIFXML_LICENSE
    files.update(extra or {})
    for rel, data in files.items():
        full = os.path.join(root, rel)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "wb") as f:
            f.write(data)
    return root


class PackageCheckTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(prefix="package-check-")
        self.root = self.tmp.name

    def tearDown(self):
        self.tmp.cleanup()

    def run_check(self, path, platform="linux", package=False, tracked=None, expected=None):
        with redirect_stdout(io.StringIO()):
            bad, _ = pc.check(path, platform, package, tracked, expected)
        return bad

    def assert_fails(self, bad, text):
        self.assertTrue(any(text in b for b in bad), f"no finding with {text!r} in {bad}")

    def test_clean_exports_pass(self):
        for platform in ("linux", "windows"):
            self.assertEqual([], self.run_check(export(os.path.join(self.root, platform), platform), platform))

    def test_game_pack_fails(self):
        bad = self.run_check(export(self.root, extra={"Xml.m2d": b"MS2F" + b"\0" * 60}))
        self.assert_fails(bad, "Xml.m2d: a .m2d file")

    def test_game_file_renamed_to_an_allowed_name_fails(self):
        d = pc.DATA_DIR["linux"]
        bad = self.run_check(export(self.root, extra={f"{d}/NLayer.dll": b"MS2F" + b"\0" * 60}))
        self.assert_fails(bad, "starts like a game file")

    def test_unknown_file_fails(self):
        d = pc.DATA_DIR["linux"]
        bad = self.run_check(export(self.root, extra={f"{d}/Extra.dll": PE, "notes.md": b"x"}))
        self.assert_fails(bad, "Extra.dll: not on the allow-list")
        self.assert_fails(bad, "notes.md: not on the allow-list")

    def test_compiled_ui_code_fails(self):
        d = pc.DATA_DIR["windows"]
        bad = self.run_check(export(self.root, "windows", extra={f"{d}/Ms2.UiCode.dll": PE}), "windows")
        self.assert_fails(bad, "Ms2.UiCode.dll: named like")

    def test_pack_with_game_texture_fails(self):
        bad = self.run_check(export(self.root, pck_files={**GOOD_PCK, "ui/skin.dds": b"DDS " + b"\0" * 60}))
        self.assert_fails(bad, "ui/skin.dds")

    def test_pack_with_a_test_scene_fails(self):
        for i, name in enumerate(("tests/hud_once.tscn.remap", "tests/GpuCensus.cs", "audio_probe.tscn.remap", "net/Replay.tscn.remap")):
            bad = self.run_check(export(os.path.join(self.root, str(i)), pck_files={**GOOD_PCK, name: b"[remap]"}))
            self.assertTrue(any("test or probe scene" in b for b in bad), (name, bad))

    def test_pack_with_game_file_under_an_allowed_name_fails(self):
        bad = self.run_check(export(self.root, pck_files={**GOOD_PCK, "ui/look.tres": b"CWS\x0a" + b"\0" * 60}))
        self.assert_fails(bad, "ui/look.tres: starts like a game file")

    def test_any_file_left_out_is_reported(self):
        for platform in ("linux", "windows"):
            root = export(os.path.join(self.root, platform), platform, package=True)
            for e in pc.entries(root):
                if e.path == "MS2Godot.console.exe":
                    continue   # the export makes one only when the preset asks for it
                full = os.path.join(root, e.path)
                os.rename(full, os.path.join(self.root, "away"))
                self.assertIn(f"{e.path}: missing", self.run_check(root, platform, package=True))
                os.rename(os.path.join(self.root, "away"), full)
            self.assertEqual([], self.run_check(root, platform, package=True))

    def test_a_file_the_deps_name_must_be_there(self):
        for platform, left_out in (("linux", None), ("windows", "mscordaccore_amd64_amd64_10.0.1426.52326.dll")):
            d = pc.DATA_DIR[platform]
            root = export(os.path.join(self.root, platform), platform)
            with open(os.path.join(root, d, "MS2Godot.deps.json"), "rb") as f:
                named = pc.deps_assets(pc.Entry("deps", 0, lambda n, b=f.read(): b))
            more = sorted(named) + ["System.Linq.dll", "de/Microsoft.CodeAnalysis.CSharp.resources.dll"] + ([left_out] if left_out else [])
            with open(os.path.join(root, d, "MS2Godot.deps.json"), "wb") as f:
                f.write(deps(more))
            # the publish names the debugger's versioned copy on Windows and does not ship it: no finding
            self.assertEqual([f"{d}/System.Linq.dll: missing", f"{d}/de/Microsoft.CodeAnalysis.CSharp.resources.dll: missing"],
                             self.run_check(root, platform))

    def test_pack_entries_left_out_are_reported(self):
        # the names of the exported scenes are the prediction's but for the folder, which is the export's own
        expected = {"project.binary", "scripts/Main.cs", "scenes/main.tscn.remap", ".godot/exported/0/export-0-main.scn"}
        self.assertEqual([], self.run_check(export(os.path.join(self.root, "ok")), expected=expected))
        for i, n in enumerate(GOOD_PCK):
            root = export(os.path.join(self.root, str(i)), pck_files={k: v for k, v in GOOD_PCK.items() if k != n})
            name = n.replace("/exported/1/", "/exported/0/")
            self.assertEqual([f"MS2Godot.pck:{name}: missing"], self.run_check(root, expected=expected))
        self.assertEqual(["MS2Godot.pck:project.binary: missing"], self.run_check(export(os.path.join(self.root, "empty"), pck_files={})))

    def test_pack_with_generated_code_fails(self):
        files = {**GOOD_PCK, "generated/Ui.cs": b"class A {}", "ui/Dialog.cs": b"// <ms2-generated>\nclass B {}"}
        bad = self.run_check(export(self.root, pck_files=files))
        self.assert_fails(bad, "generated/Ui.cs: in a generated/ folder")
        self.assert_fails(bad, "ui/Dialog.cs: generated UI code")

    def test_pack_entries_must_be_tracked(self):
        tracked = {"scripts/Main.cs"}
        bad = self.run_check(export(self.root), tracked=tracked)
        self.assert_fails(bad, "scenes/main.tscn.remap: not a file tracked in game/")
        self.assertEqual([], self.run_check(export(os.path.join(self.root, "b")),
                                            tracked=tracked | {"scenes/main.tscn"}))

    def test_pack_app_icon_import_passes_and_other_imports_fail(self):
        icon_pck = {
            **GOOD_PCK,
            "icon.svg": b"<svg xmlns=\"http://www.w3.org/2000/svg\"/>",
            "icon.svg.import": b"[remap]\nimporter=\"texture\"\n",
            ".godot/imported/icon.svg-0123456789abcdef.ctex": b"GST2\0\0\0\0",
        }
        tracked = {"scripts/Main.cs", "scenes/main.tscn", "icon.svg"}
        self.assertEqual([], self.run_check(export(os.path.join(self.root, "ok"), pck_files=icon_pck), tracked=tracked))
        bad = self.run_check(export(os.path.join(self.root, "untracked"), pck_files=icon_pck),
                             tracked={"scripts/Main.cs", "scenes/main.tscn"})
        self.assert_fails(bad, "icon.svg: not a file tracked in game/")
        self.assert_fails(bad, "icon.svg.import: not a file tracked in game/")
        bad = self.run_check(export(os.path.join(self.root, "other"), pck_files={
            **GOOD_PCK,
            "ui/skin.svg.import": b"[remap]\n",
            ".godot/imported/skin.svg-0123456789abcdef.ctex": b"GST2\0\0\0\0",
        }))
        self.assert_fails(bad, "ui/skin.svg.import: not on the pack allow-list")
        self.assert_fails(bad, ".godot/imported/skin.svg-0123456789abcdef.ctex: not on the pack allow-list")

    def test_pad_prompt_glyphs_pass_only_when_tracked(self):
        glyphs = {
            **GOOD_PCK,
            "ui/pad_prompts/License.txt": b"Input Prompts (1.5A)\nLicense: (Creative Commons Zero, CC0)\n",
            "ui/pad_prompts/switch/switch_button_zl.svg.import": b"[remap]\nimporter=\"texture\"\n",
            "ui/pad_prompts/switch2/switch_button_zl.svg.import": b"[remap]\nimporter=\"texture\"\n",
            ".godot/imported/switch_button_zl.svg-0123456789abcdef0123456789abcdef.ctex": b"GST2\0\0\0\0",
            ".godot/imported/switch_button_zl.svg-fedcba9876543210fedcba9876543210.ctex": b"GST2\0\0\0\0",
        }
        tracked = {"scripts/Main.cs", "scenes/main.tscn", "ui/pad_prompts/License.txt",
                   "ui/pad_prompts/switch/switch_button_zl.svg", "ui/pad_prompts/switch2/switch_button_zl.svg"}
        self.assertEqual([], self.run_check(export(os.path.join(self.root, "ok"), pck_files=glyphs), tracked=tracked))
        # a texture of a glyph not tracked under ui/pad_prompts, and any glyph texture without the tracked list
        stray = {**glyphs, ".godot/imported/skin.svg-0123456789abcdef0123456789abcdef.ctex": b"GST2\0\0\0\0"}
        bad = self.run_check(export(os.path.join(self.root, "stray"), pck_files=stray), tracked=tracked)
        self.assertEqual(1, len(bad), bad)
        self.assert_fails(bad, ".godot/imported/skin.svg-0123456789abcdef0123456789abcdef.ctex: not on the pack allow-list")
        bad = self.run_check(export(os.path.join(self.root, "norepo"), pck_files=glyphs))
        self.assert_fails(bad, ".godot/imported/switch_button_zl.svg-0123456789abcdef0123456789abcdef.ctex: not on the pack allow-list")
        # a glyph import whose SVG is not tracked fails as any untracked pack entry
        bad = self.run_check(export(os.path.join(self.root, "untracked"), pck_files=glyphs),
                             tracked=tracked - {"ui/pad_prompts/switch2/switch_button_zl.svg"})
        self.assert_fails(bad, "ui/pad_prompts/switch2/switch_button_zl.svg.import: not a file tracked in game/")

    def test_font_under_another_name_fails(self):
        font = b"\x00\x01\x00\x00" + struct.pack(">HHHH", 12, 128, 3, 64) + b"\0" * 52
        bad = self.run_check(export(self.root, pck_files={**GOOD_PCK, "ui/font.res": font}))
        self.assert_fails(bad, "ui/font.res: a TrueType font")
        self.assertEqual([], self.run_check(export(os.path.join(self.root, "b"), pck_files={
            **GOOD_PCK, ".godot/uid_cache.bin": b"\x00\x01\x00\x00\x00\x00\x00\x00" + b"\1" * 56})))

    def test_pack_format_4_is_read(self):
        bad = self.run_check(export(self.root, extra={"MS2Godot.pck": pck({**GOOD_PCK, "a.ogg": b"OggS"}, 4)}))
        self.assert_fails(bad, "a.ogg")

    def test_windows_package_with_linux_compiler_fails(self):
        d = pc.DATA_DIR["windows"]
        root = export(self.root, "windows")
        os.remove(os.path.join(root, d, "crossgen2", "crossgen2.exe"))
        with open(os.path.join(root, d, "crossgen2", "crossgen2"), "wb") as f:
            f.write(ELF)
        bad = self.run_check(root, "windows")
        self.assert_fails(bad, "crossgen2/crossgen2.exe: missing")
        self.assert_fails(bad, "the per-install UI code compiler of the other platform")

    def test_wrong_binary_format_fails(self):
        d = pc.DATA_DIR["windows"]
        bad = self.run_check(export(self.root, "windows", extra={f"{d}/coreclr.dll": ELF}), "windows")
        self.assert_fails(bad, "coreclr.dll: not a PE image")

    def test_composite_image_outside_deps_passes(self):
        d = pc.DATA_DIR["linux"]
        self.assertEqual([], self.run_check(export(self.root)))
        bad = self.run_check(export(os.path.join(self.root, "b"), extra={f"{d}/MS2Godot.r2r.dll": b"text\n"}))
        self.assert_fails(bad, "MS2Godot.r2r.dll: not a PE image")

    def test_framework_name_not_in_deps_fails(self):
        d = pc.DATA_DIR["linux"]
        bad = self.run_check(export(self.root, extra={f"{d}/System.Extra.dll": PE, f"{d}/ko/Microsoft.CodeAnalysis.resources.dll": PE}))
        self.assert_fails(bad, "System.Extra.dll: not named in MS2Godot.deps.json")
        self.assert_fails(bad, "ko/Microsoft.CodeAnalysis.resources.dll: not named in MS2Godot.deps.json")
        bad = self.run_check(export(os.path.join(self.root, "b"), extra={f"{d}/MS2Godot.deps.json": b"{}"}))
        self.assert_fails(bad, "MS2Godot.deps.json: no targets")
        root = export(os.path.join(self.root, "c"))
        os.remove(os.path.join(root, d, "MS2Godot.deps.json"))
        self.assert_fails(self.run_check(root), "MS2Godot.deps.json: missing")

    def test_compiler_folder_holds_only_the_compiler(self):
        for platform, extra in (("windows", "Other.dll"), ("linux", "libother.so"), ("linux", "System.Extra.dll")):
            d = pc.DATA_DIR[platform]
            blob = PE if platform == "windows" or extra.endswith(".dll") else ELF
            bad = self.run_check(export(os.path.join(self.root, platform + extra), platform,
                                        extra={f"{d}/crossgen2/{extra}": blob}), platform)
            self.assert_fails(bad, f"crossgen2/{extra}: not on the allow-list")

    def test_archive_links_and_outside_paths_fail(self):
        tar = os.path.join(self.root, "p.tar")
        with tarfile.open(tar, "w") as t:
            for name in ("x/MS2Godot.pck", "x/../evil.so"):
                ti = tarfile.TarInfo(name)
                ti.size = 4
                t.addfile(ti, io.BytesIO(ELF[:4]))
            ti = tarfile.TarInfo("x/MS2Godot.x86_64")
            ti.type, ti.linkname = tarfile.SYMTYPE, "/usr/bin/sh"
            t.addfile(ti)
        bad = self.run_check(tar)
        self.assert_fails(bad, "../evil.so: an absolute or ../ path")
        self.assert_fails(bad, "MS2Godot.x86_64: a link or special file")
        zp = os.path.join(self.root, "p.zip")
        with zipfile.ZipFile(zp, "w") as z:
            i = zipfile.ZipInfo("x/MS2Godot.exe")
            i.create_system, i.external_attr = 3, (0o120777 << 16)
            z.writestr(i, "C:/Windows/notepad.exe")
            z.writestr("x/MS2Godot.pck", b"GDPC")
        self.assert_fails(self.run_check(zp, "windows"), "MS2Godot.exe: a link or special file")

    def test_package_needs_licences(self):
        bad = self.run_check(export(self.root), package=True)
        self.assert_fails(bad, "LICENSE.txt: missing")

    def test_package_needs_the_denoiser_setup(self):
        root = export(self.root, package=True)
        os.remove(os.path.join(root, pc.DENOISER_DIR, "setup-denoiser.sh"))
        self.assert_fails(self.run_check(root, package=True), "denoiser-setup/setup-denoiser.sh: missing")

    def test_denoiser_setup_holds_only_the_listed_files(self):
        root = export(self.root, package=True, extra={"denoiser-setup/extra.txt": b"x", "denoiser-setup/ngx/more.cpp": b"x"})
        bad = self.run_check(root, package=True)
        self.assert_fails(bad, "denoiser-setup/extra.txt: not on the allow-list")
        self.assert_fails(bad, "denoiser-setup/ngx/more.cpp: not on the allow-list")
        # an export folder (not a package) has no denoiser-setup folder at all
        self.assert_fails(self.run_check(export(os.path.join(self.root, "e"), extra={"denoiser-setup/build.sh": b"x"})),
                          "denoiser-setup/build.sh: not on the allow-list")

    def test_nvidia_sdk_files_fail_anywhere(self):
        d = pc.DATA_DIR["linux"]
        names = ["nvsdk_ngx_s.lib", "libnvsdk_ngx.a", "libnvidia-ngx-dlssd.so.310.9.16", "nvngx_dlssd.dll", "NVNGX_DLSSD.DLL"]
        for n in names:
            for where in (n, f"denoiser/{n}", f"denoiser-setup/{n}", f"{d}/{n}"):
                with self.subTest(where=where):
                    root = os.path.join(self.root, where.replace("/", "_"))
                    bad = self.run_check(export(root, package=True, extra={where: ELF}), package=True)
                    self.assert_fails(bad, f"{where}: an NVIDIA SDK file")
        # also inside the pack
        bad = self.run_check(export(os.path.join(self.root, "p"), pck_files={**GOOD_PCK, "bin/nvngx_dlssd.dll": PE}))
        self.assert_fails(bad, "nvngx_dlssd.dll: an NVIDIA SDK file")

    def test_the_web_pages_folder_is_optional_but_whole(self):
        webview = {f"{pc.WEBVIEW_DIR}/{n}": (ELF if n == "ms2-webhost" else b"our file\n") for n in pc.WEBVIEW}
        webview["THIRD-PARTY-NOTICES.txt"] = NIFXML_NOTICE_BYTES + "\n\n".join(pc.CEF_NOTICE).encode()
        self.assertEqual([], self.run_check(export(os.path.join(self.root, "a"), package=True), package=True))
        self.assertEqual([], self.run_check(export(os.path.join(self.root, "b"), package=True, extra=webview), package=True))
        part = {k: v for k, v in webview.items() if not k.endswith("cef-pin.txt")}
        self.assert_fails(self.run_check(export(os.path.join(self.root, "c"), package=True, extra=part), package=True),
                          "webview/cef-pin.txt: missing")
        bad = self.run_check(export(os.path.join(self.root, "d"), package=True,
                                    extra={**webview, "webview/ms2-webhost": b"#!/bin/sh\n", "webview/x.txt": b"x"}), package=True)
        self.assert_fails(bad, "webview/ms2-webhost: not an ELF image")
        self.assert_fails(bad, "webview/x.txt: not on the allow-list")
        # not in a Windows package, and not in an export folder
        win = export(os.path.join(self.root, "w"), "windows", package=True, extra={"webview/cef-pin.txt": b"x"})
        self.assert_fails(self.run_check(win, "windows", package=True), "webview/cef-pin.txt: not on the allow-list")
        self.assert_fails(self.run_check(export(os.path.join(self.root, "e"), extra={"webview/cef-pin.txt": b"x"})),
                          "webview/cef-pin.txt: not on the allow-list")

    def test_a_package_with_the_page_renderer_carries_the_cef_licence_text(self):
        webview = {f"{pc.WEBVIEW_DIR}/{n}": (ELF if n == "ms2-webhost" else b"our file\n") for n in pc.WEBVIEW}
        bad = self.run_check(export(os.path.join(self.root, "a"), package=True, extra=webview), package=True)
        self.assert_fails(bad, "THIRD-PARTY-NOTICES.txt: no CEF wrapper licence text")
        # a link alone is not the text
        link = {**webview, "THIRD-PARTY-NOTICES.txt": b"libcef_dll_wrapper: https://github.com/chromiumembedded/cef/blob/master/LICENSE.txt\n"}
        self.assert_fails(self.run_check(export(os.path.join(self.root, "b"), package=True, extra=link), package=True),
                          "THIRD-PARTY-NOTICES.txt: no CEF wrapper licence text")
        # the real notices pass, folded and with Windows line ends too
        with open(os.path.join(os.path.dirname(__file__), "THIRD-PARTY-NOTICES.txt"), "rb") as f:
            real = f.read()
        for i, text in enumerate((real, real.replace(b"\n", b"\r\n"))):
            ok = self.run_check(export(os.path.join(self.root, f"r{i}"), package=True,
                                       extra={**webview, "THIRD-PARTY-NOTICES.txt": text}), package=True)
            self.assertEqual([], ok)
        # no renderer, no rule
        self.assertEqual([], self.run_check(export(os.path.join(self.root, "c"), package=True), package=True))

    def test_a_package_carries_the_licence_text_of_linked_code(self):
        with open(os.path.join(os.path.dirname(__file__), "THIRD-PARTY-NOTICES.txt"), "rb") as f:
            real = f.read()
        for platform in ("linux", "windows"):
            self.assertEqual([], self.run_check(export(os.path.join(self.root, f"ok_{platform}"), platform, package=True,
                                                       extra={"THIRD-PARTY-NOTICES.txt": real}), platform, package=True))
        parts = {**pc.LINKED_NOTICE, **pc.LINKED_NOTICE_WINDOWS}
        for i, (part, phrases) in enumerate(parts.items()):
            with self.subTest(part=part):
                stub = "\n".join(pc.NIFXML_NOTICE + [n for k, v in parts.items() if k != part for n in v] + phrases[1:]).encode()
                def errors(platform):
                    root = export(os.path.join(self.root, f"{platform}{i}"), platform, package=True, extra={"THIRD-PARTY-NOTICES.txt": stub})
                    return self.run_check(root, platform, package=True)
                self.assert_fails(errors("windows"), f"THIRD-PARTY-NOTICES.txt: no {part} licence text")
                if part in pc.LINKED_NOTICE_WINDOWS:
                    self.assertEqual([], errors("linux"))
                else:
                    self.assert_fails(errors("linux"), f"THIRD-PARTY-NOTICES.txt: no {part} licence text")

    def test_copyright_lines_the_engine_patches_add_are_in_the_notices(self):
        here = os.path.dirname(os.path.abspath(__file__))
        with open(os.path.join(here, "THIRD-PARTY-NOTICES.txt"), encoding="utf-8") as f:
            notices = " ".join(f.read().split())
        patches = os.path.join(here, "..", "..", "engine", "patches")
        seen = set()
        for name in sorted(os.listdir(patches)):
            if not name.endswith(".patch"):
                continue
            with open(os.path.join(patches, name), encoding="utf-8", errors="replace") as f:
                for line in f:
                    m = re.match(r"\+.*?(Copyright \([cC]\) [0-9].*?)(?: All rights reserved.*|\s*\*/\s*|\s*)$", line)
                    if m:
                        seen.add(m[1])
        self.assertIn("Copyright (c) 2023 Electronic Arts Inc.", seen)
        for line in sorted(seen):
            self.assertIn(line, notices)

    def test_cef_files_fail_anywhere(self):
        names = ["libcef.so", "chrome-sandbox", "chrome_100_percent.pak", "resources.pak", "v8_context_snapshot.bin",
                 "icudtl.dat", "libvk_swiftshader.so", "vk_swiftshader_icd.json", "libvulkan.so.1", "libEGL.so", "libGLESv2.so"]
        for n in names:
            for where in (n, f"webview/{n}", f"webview/locales/{n}", f"{pc.DATA_DIR['linux']}/{n}"):
                with self.subTest(where=where):
                    root = os.path.join(self.root, where.replace("/", "_"))
                    bad = self.run_check(export(root, package=True, extra={where: ELF}), package=True)
                    self.assert_fails(bad, f"{where}: a CEF file")

    def test_the_real_package_files_pass(self):
        # package.py's list and package-check.py's list name the same files, and they exist in the repository
        spec = importlib.util.spec_from_file_location("package_py", os.path.join(os.path.dirname(__file__), "package.py"))
        pk = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(pk)
        self.assertEqual(sorted(pk.DENOISER_SETUP), sorted(pc.DENOISER_SETUP))
        for rel in pk.DENOISER_SETUP:
            self.assertTrue(os.path.isfile(os.path.join(pk.REPO, "engine", "denoiser", rel)), rel)
        self.assertEqual(sorted(pk.WEBVIEW_SETUP + ["ms2-webhost"]), sorted(pc.WEBVIEW))
        for rel in pk.WEBVIEW_SETUP:
            self.assertTrue(os.path.isfile(os.path.join(pk.REPO, "engine", "webhost", rel)), rel)
        self.assertEqual(sorted(pk.NIFXML_FILES), sorted(pc.NIFXML_FILES))
        for rel in pk.NIFXML_FILES:
            self.assertTrue(os.path.isfile(os.path.join(pk.REPO, "external", "nifxml", rel)), rel)
        with open(os.path.join(pk.REPO, "external", "nifxml", "nif.xml"), "rb") as f:
            self.assertEqual(hashlib.sha256(f.read()).hexdigest(), pc.NIFXML_SHA256)
        with open(os.path.join(os.path.dirname(__file__), "publish.sh"), encoding="utf-8") as f:
            pub = f.read()
        self.assertNotIn("which it can download", pub)
        self.assertIn("nifxml/", pub)

    def test_readme_names_the_web_pages_setup_only_when_it_is_in_the_package(self):
        here = os.path.dirname(os.path.abspath(__file__))
        host = os.path.join(self.root, "ms2-webhost")
        with open(host, "wb") as f:
            f.write(ELF)
        for platform, webhost, packed in (("linux", host, True), ("linux", "", False), ("windows", "", False),
                                          ("windows", host, False)):
            with self.subTest(platform=platform, webhost=bool(webhost)):
                out = tempfile.mkdtemp(dir=self.root)
                exp = os.path.join(out, "export")
                os.mkdir(exp)
                with open(os.path.join(exp, "MS2Godot.exe" if platform == "windows" else "MS2Godot.x86_64"), "wb") as f:
                    f.write(PE if platform == "windows" else ELF)
                r = subprocess.run([sys.executable, "-I", os.path.join(here, "package.py"), platform, exp, out, "abc123456"],
                                   capture_output=True, text=True, env={**os.environ, "MS2_WEBHOST": webhost})
                self.assertEqual(0, r.returncode, r.stderr)
                path = r.stdout.strip()
                if platform == "windows":
                    with zipfile.ZipFile(path) as z:
                        names, readme = z.namelist(), z.read(f"MS2Godot-abc123456-{platform}-x86_64/README.txt")
                else:
                    with tarfile.open(path) as a:
                        names, readme = a.getnames(), a.extractfile(f"MS2Godot-abc123456-{platform}-x86_64/README.txt").read()
                self.assertEqual(packed, any(n.endswith("/webview/setup-webview.sh") for n in names))
                self.assertEqual(packed, b"webview" in readme)
                self.assertIn(b"the web browser, notice and visitors book windows", readme)
                self.assertNotRegex(readme, rb"@[A-Z]+@")

    def test_package_needs_nifxml(self):
        root = export(self.root, package=True)
        for rel in pc.NIFXML_FILES:
            p = os.path.join(root, pc.NIFXML_DIR, rel)
            if os.path.exists(p):
                os.remove(p)
        bad = self.run_check(root, package=True)
        self.assert_fails(bad, "nifxml/nif.xml: missing")
        self.assert_fails(bad, "nifxml/LICENSE: missing")

    def test_shipped_nifxml_in_package(self):
        with open(os.path.join(os.path.dirname(__file__), "THIRD-PARTY-NOTICES.txt"), "rb") as f:
            real_notices = f.read()
        nif_pkg = {
            "nifxml/nif.xml": REAL_NIFXML,
            "nifxml/LICENSE": REAL_NIFXML_LICENSE,
            "THIRD-PARTY-NOTICES.txt": real_notices,
        }
        for platform in ("linux", "windows"):
            self.assertEqual([], self.run_check(export(os.path.join(self.root, f"ok_{platform}"), platform,
                                                       package=True, extra=nif_pkg), platform, package=True))
        # altered nif.xml fails the SHA-256 pin
        bad_hash = self.run_check(export(os.path.join(self.root, "hash"), package=True,
                                         extra={**nif_pkg, "nifxml/nif.xml": b"<?xml version=\"1.0\"?><niftoolsxml/>\n"}), package=True)
        self.assert_fails(bad_hash, "nifxml/nif.xml: SHA-256 does not match")
        # nif.xml without its LICENSE fails
        root_nolic = export(os.path.join(self.root, "nolic"), package=True, extra=nif_pkg)
        os.remove(os.path.join(root_nolic, "nifxml", "LICENSE"))
        self.assert_fails(self.run_check(root_nolic, package=True), "nifxml/LICENSE: missing")
        # LICENSE without nif.xml fails
        root_nonif = export(os.path.join(self.root, "nonif"), package=True, extra=nif_pkg)
        os.remove(os.path.join(root_nonif, "nifxml", "nif.xml"))
        self.assert_fails(self.run_check(root_nonif, package=True), "nifxml/nif.xml: missing")
        # bogus LICENSE text fails
        bad_lic = self.run_check(export(os.path.join(self.root, "badlic"), package=True,
                                        extra={**nif_pkg, "nifxml/LICENSE": b"not a licence\n"}), package=True)
        self.assert_fails(bad_lic, "nifxml/LICENSE: not the GPL-3.0")
        # missing nifxml notice in THIRD-PARTY-NOTICES.txt fails
        no_notice = {**nif_pkg, "THIRD-PARTY-NOTICES.txt": b"text\n"}
        self.assert_fails(self.run_check(export(os.path.join(self.root, "nonotice"), package=True, extra=no_notice), package=True),
                          "THIRD-PARTY-NOTICES.txt: no nifxml GPL-3.0")
        # any other XML or extra file in nifxml/ still fails
        for stray in ("nifxml/other.xml", "stray.xml", "Xml/item.xml"):
            with self.subTest(stray=stray):
                bad = self.run_check(export(os.path.join(self.root, stray.replace("/", "_")), package=True,
                                            extra={**nif_pkg, stray: REAL_NIFXML}), package=True)
                self.assert_fails(bad, f"{stray}: a .xml file")
        bad_extra = self.run_check(export(os.path.join(self.root, "extra"), package=True,
                                          extra={**nif_pkg, "nifxml/extra.txt": b"x"}), package=True)
        self.assert_fails(bad_extra, "nifxml/extra.txt: not on the allow-list")
        # not in a bare export folder (not a package), and never inside MS2Godot.pck
        self.assert_fails(self.run_check(export(os.path.join(self.root, "exp"), extra={"nifxml/nif.xml": REAL_NIFXML})),
                          "nifxml/nif.xml: a .xml file")
        self.assert_fails(self.run_check(export(os.path.join(self.root, "pck"), pck_files={**GOOD_PCK, "nifxml/nif.xml": REAL_NIFXML})),
                          "MS2Godot.pck:nifxml/nif.xml: a .xml file")

    def test_shipped_ofl_font_in_pack(self):
        ttf = b"\x00\x01\x00\x00" + struct.pack(">HHHH", 12, 128, 3, 64) + b"\0" * 52
        with open(os.path.join(os.path.dirname(__file__), "THIRD-PARTY-NOTICES.txt"), "rb") as f:
            real_notices = f.read()
        font_pck = {**GOOD_PCK, "fonts/FiraSans-Regular.ttf": ttf, "fonts/OFL.txt": b"SIL OPEN FONT LICENSE Version 1.1\n"}
        tracked = {"scripts/Main.cs", "scenes/main.tscn", "fonts/FiraSans-Regular.ttf", "fonts/OFL.txt"}
        self.assertEqual([], self.run_check(export(os.path.join(self.root, "ok"), pck_files=font_pck, package=True,
                                                   extra={"THIRD-PARTY-NOTICES.txt": real_notices}), package=True, tracked=tracked))
        # missing OFL 1.1 licence text in THIRD-PARTY-NOTICES.txt fails for a release package
        bad_notice = self.run_check(export(os.path.join(self.root, "no_ofl"), pck_files=font_pck, package=True), package=True)
        self.assert_fails(bad_notice, "THIRD-PARTY-NOTICES.txt: no SIL OFL 1.1 licence text")
        # any other .ttf, auto-imported .ttf.import, or .fontdata still fails
        bad_other = self.run_check(export(os.path.join(self.root, "other"), pck_files={**GOOD_PCK, "fonts/Other.ttf": ttf}))
        self.assert_fails(bad_other, "fonts/Other.ttf: a .ttf file")
        bad_imp = self.run_check(export(os.path.join(self.root, "imp"), pck_files={**font_pck, "fonts/FiraSans-Regular.ttf.import": b"[remap]\n"}))
        self.assert_fails(bad_imp, "fonts/FiraSans-Regular.ttf.import: not on the pack allow-list")
        bad_fd = self.run_check(export(os.path.join(self.root, "fd"), pck_files={**font_pck, ".godot/imported/FiraSans-Regular.ttf-deadbeef.fontdata": b"RSRC"}))
        self.assert_fails(bad_fd, ".godot/imported/FiraSans-Regular.ttf-deadbeef.fontdata: not on the pack allow-list")

    def test_shipped_branding_images_in_pack(self):
        png = b"\x89PNG\r\n\x1a\n" + b"\0" * 56
        names = (
            "ms2-cover.png",
            "ms2-cover-nocube.png",
            "ms2-cube-left-m.png",
            "ms2-cube-right-s.png",
            "ms2-cube-top-2.png",
        )
        branding_pck = {**GOOD_PCK}
        tracked = {"scripts/Main.cs", "scenes/main.tscn"}
        for n in names:
            branding_pck[f"branding/{n}"] = png
            branding_pck[f"branding/{n}.import"] = b"[remap]\nimporter=\"texture\"\n"
            branding_pck[f".godot/imported/{n}-0123456789abcdef.ctex"] = b"GST2\0\0\0\0"
            tracked.add(f"branding/{n}")
        for platform in ("linux", "windows"):
            self.assertEqual([], self.run_check(export(os.path.join(self.root, f"ok_{platform}"), platform,
                                                       pck_files=branding_pck), platform, tracked=tracked))
        # --repo still enforces that every branding entry comes from a tracked game/ file
        bad_untracked = self.run_check(export(os.path.join(self.root, "untracked"), pck_files=branding_pck),
                                       tracked=tracked - {"branding/ms2-cover.png"})
        self.assert_fails(bad_untracked, "branding/ms2-cover.png: not a file tracked in game/")
        self.assert_fails(bad_untracked, "branding/ms2-cover.png.import: not a file tracked in game/")
        # a sixth png under branding/ (and its .import / .ctex) must still fail
        bad_sixth = self.run_check(export(os.path.join(self.root, "sixth"), pck_files={
            **branding_pck,
            "branding/other.png": png,
            "branding/other.png.import": b"[remap]\n",
            ".godot/imported/other.png-0123456789abcdef.ctex": b"GST2\0\0\0\0",
        }))
        self.assert_fails(bad_sixth, "branding/other.png: a .png file")
        self.assert_fails(bad_sixth, "branding/other.png.import: not on the pack allow-list")
        self.assert_fails(bad_sixth, ".godot/imported/other.png-0123456789abcdef.ctex: not on the pack allow-list")
        # a game-shaped png elsewhere still fails
        bad_elsewhere = self.run_check(export(os.path.join(self.root, "elsewhere"),
                                              pck_files={**GOOD_PCK, "ui/portrait.png": png}))
        self.assert_fails(bad_elsewhere, "ui/portrait.png: a .png file")
        # game magic hidden behind an allow-listed branding path still fails
        bad_magic = self.run_check(export(os.path.join(self.root, "magic"),
                                          pck_files={**GOOD_PCK, "branding/ms2-cover.png": b"DDS " + b"\0" * 60}))
        self.assert_fails(bad_magic, "branding/ms2-cover.png: starts like a game file")
        # source SVGs under branding/src/ must not enter the pack
        bad_src = self.run_check(export(os.path.join(self.root, "src"),
                                        pck_files={**GOOD_PCK, "branding/src/ms2-cover.svg": b"<svg/>"}))
        self.assert_fails(bad_src, "branding/src/ms2-cover.svg: not on the pack allow-list")
        # loose branding png outside the pack still fails
        bad_loose = self.run_check(export(os.path.join(self.root, "loose"),
                                          extra={"branding/ms2-cover.png": png}))
        self.assert_fails(bad_loose, "branding/ms2-cover.png: a .png file")

    def test_archives(self):
        src = export(os.path.join(self.root, "src"), "linux", package=True)
        tar = os.path.join(self.root, "p.tar.xz")
        with tarfile.open(tar, "w:xz") as t:
            t.add(src, "MS2Godot-x-linux-x86_64")
        self.assertEqual([], self.run_check(tar, package=True))
        winsrc = export(os.path.join(self.root, "win"), "windows", package=True, extra={"Data/Xml.m2h": b"x"})
        zp = os.path.join(self.root, "p.zip")
        with zipfile.ZipFile(zp, "w") as z:
            for d, _, fs in os.walk(winsrc):
                for f in fs:
                    full = os.path.join(d, f)
                    z.write(full, "MS2Godot-x-windows-x86_64/" + os.path.relpath(full, winsrc).replace(os.sep, "/"))
        self.assert_fails(self.run_check(zp, "windows", package=True), "Data/Xml.m2h")


PRESETS = """[preset.0]

name="Linux"
platform="Linux"
include_filter="fonts/FiraSans-Regular.ttf, fonts/OFL.txt, ui/pad_prompts/License.txt"
exclude_filter="local.cfg, *.example.cfg, tests/*, audio_probe.tscn, icon.png, branding/src/*"

[preset.0.options]

include_filter="not/a/preset/filter.txt"

[preset.1]

name="Windows"
platform="Windows Desktop"
include_filter="fonts/FiraSans-Regular.ttf, fonts/OFL.txt, ui/pad_prompts/License.txt"
exclude_filter="local.cfg, *.example.cfg, tests/*, audio_probe.tscn, icon.png, branding/src/*"
"""
PROJECT = b'config/icon="res://icon.svg"\nboot_splash/image="res://branding/ms2-cover.png"\nrun/main_scene="res://main.tscn"\n'
GLYPHS = ["ui/pad_prompts/License.txt", "ui/pad_prompts/switch/zl.svg", "ui/pad_prompts/switch/zl.svg.import",
          "ui/pad_prompts/switch2/zl.svg", "ui/pad_prompts/switch2/zl.svg.import"]


def texture_import(path):
    """The .import of an image: the texture it names carries the md5 of the image's res:// path."""
    name, h = path.rsplit("/", 1)[-1], hashlib.md5(("res://" + path).encode()).hexdigest()
    return f'[remap]\n\nimporter="texture"\ndest_files=["res://.godot/imported/{name}-{h}.ctex"]\n'.encode()


# game/ files of a small project: the tracked set and what each holds
FILES = {
    "project.godot": PROJECT, "export_presets.cfg": PRESETS.encode(), "MS2Godot.csproj": b"<Project/>",
    "main.tscn": b"[gd_scene]\n", "default_bus_layout.tres": b"[gd_resource]\n", "scripts/Main.cs": b"class Main {}\n",
    "scripts/Main.cs.uid": b"uid://x\n", "shaders/a.gdshader": b"shader_type spatial;\n",
    "shaders/a.gdshaderinc": b"// inc\n", "icon.svg": b"<svg/>", "icon.png": b"\x89PNG", "settings.example.cfg": b"[x]\n",
    "icon.svg.import": texture_import("icon.svg"),
    "branding/ms2-cover.png": b"\x89PNG", "branding/src/.gdignore": b"", "branding/src/ms2-cover.svg": b"<svg/>",
    "fonts/FiraSans-Regular.ttf": b"\x00\x01\x00\x00 font", "fonts/FiraSans-Regular.ttf.import": b'[remap]\nimporter="keep"\n',
    "fonts/OFL.txt": b"OFL\n", "tests/T.tscn": b"[gd_scene]\n", "tests/T.cs": b"class T {}\n", "audio_probe.tscn": b"[gd_scene]\n",
    "ui/pad_prompts/License.txt": b"CC0\n",
    **{g: (b"<svg/>" if g.endswith(".svg") or g.endswith(".txt") else texture_import(g[:-len(".import")]))
       for g in GLYPHS[1:]},
}


class PredictTest(unittest.TestCase):
    """--predict: the pack a release export makes, from the tracked game/ files alone."""

    def predict(self, files=None, platform="linux"):
        files = dict(FILES if files is None else files)
        bad, names = [], []
        for name, head, body in pc.predict_pack(set(files), files["export_presets.cfg"].decode(), platform, files.__getitem__):
            names.append(name)
            why = pc.pack_entry_finding(name, head, lambda body=body: body, set(files))
            if why:
                bad.append(f"{name}: {why}")
        return bad, names

    def test_a_small_project_predicts_and_passes(self):
        for platform in ("linux", "windows"):
            bad, names = self.predict(platform=platform)
            self.assertEqual([], bad)
            self.assertIn("main.tscn.remap", names)
            self.assertTrue(any(n.startswith(".godot/exported/") and n.endswith("-main.scn") for n in names))
            self.assertIn("default_bus_layout.tres.remap", names)
            self.assertIn("scripts/Main.cs", names)
            self.assertIn("shaders/a.gdshader", names)
            self.assertIn("project.binary", names)
        # the icon and the boot splash are stored as they are next to their import; a font that is not imported is
        # stored as it is (the include filter); the licence and the glyph imports go in, the glyph SVGs do not
        _, names = self.predict()
        for n in ("icon.svg", "icon.svg.import", "branding/ms2-cover.png", "branding/ms2-cover.png.import",
                  "fonts/FiraSans-Regular.ttf", "fonts/OFL.txt", "ui/pad_prompts/License.txt",
                  "ui/pad_prompts/switch/zl.svg.import", "ui/pad_prompts/switch2/zl.svg.import"):
            self.assertIn(n, names)
        for n in ("ui/pad_prompts/switch/zl.svg", "icon.png", "MS2Godot.csproj", "scripts/Main.cs.uid", "project.godot",
                  "export_presets.cfg", "settings.example.cfg", "fonts/FiraSans-Regular.ttf.import", "tests/T.cs",
                  "tests/T.tscn.remap", "audio_probe.tscn.remap", "branding/src/ms2-cover.svg"):
            self.assertNotIn(n, names)
        # an imported file's texture name carries the md5 of its res:// path (two sets can share a file name)
        h1 = hashlib.md5(b"res://ui/pad_prompts/switch/zl.svg").hexdigest()
        h2 = hashlib.md5(b"res://ui/pad_prompts/switch2/zl.svg").hexdigest()
        self.assertIn(f".godot/imported/zl.svg-{h1}.ctex", names)
        self.assertIn(f".godot/imported/zl.svg-{h2}.ctex", names)

    def test_the_pad_glyphs_fail_on_the_list_from_before_they_were_allowed(self):
        old_pck, old_tex = pc.PCK, pc.pad_prompt_texture
        try:
            pc.PCK = [p for p in pc.PCK if p not in pc.PAD_PROMPT_PCK]   # the pack allow-list without the glyph entries
            pc.pad_prompt_texture = lambda name, tracked: False
            bad, _ = self.predict()
        finally:
            pc.PCK, pc.pad_prompt_texture = old_pck, old_tex
        self.assertEqual(5, len(bad), bad)   # the licence, 2 imports, 2 textures
        self.assertTrue(all("ui/pad_prompts/" in b or "zl.svg-" in b for b in bad), bad)
        self.assertTrue(any("zl.svg.import: not on the pack allow-list" in b for b in bad), bad)
        self.assertEqual([], self.predict()[0])

    def test_a_new_file_kind_in_the_pack_fails(self):
        # an imported sound and an image without a committed .import are imported by the export: not on the list
        bad, names = self.predict({**FILES, "audio/click.wav": b"RIFF....", "ui/skin.png": b"\x89PNG"})
        self.assertIn("audio/click.wav.import", names)
        self.assertTrue(any(n.startswith(".godot/imported/click.wav-") and n.endswith(".sample") for n in names))
        for n in ("audio/click.wav.import", "ui/skin.png.import"):
            self.assertTrue(any(b.startswith(n + ": not on the pack allow-list") for b in bad), bad)
        # a new resource kind through the include filter, and a new script folder entry
        files = {**FILES, "export_presets.cfg": PRESETS.replace("ui/pad_prompts/License.txt", "ui/pad_prompts/License.txt, data/*.json").encode(),
                 "data/table.json": b"{}"}
        self.assertTrue(any(b.startswith("data/table.json: ") for b in self.predict(files)[0]))

    def test_the_presets_exclude_filter_is_followed(self):
        files = {**FILES, "export_presets.cfg": PRESETS.replace("tests/*, ", "").encode()}
        bad, _ = self.predict(files)
        self.assertTrue(any(b.startswith("tests/T.tscn.remap: a test or probe scene") or "tests/T.cs" in b for b in bad), bad)

    def test_a_game_file_or_generated_script_in_game_fails(self):
        files = {**FILES, "scripts/X.cs": b"// <ms2-generated>\n", "movies/hud.swf": b"FWS", "export_presets.cfg": PRESETS.replace(
            "ui/pad_prompts/License.txt", "ui/pad_prompts/License.txt, movies/*").encode()}
        bad, _ = self.predict(files)
        self.assertTrue(any(b.startswith("scripts/X.cs: generated UI code") for b in bad), bad)
        self.assertTrue(any(b.startswith("movies/hud.swf: a .swf file") for b in bad), bad)

    def test_the_command_line_reports_what_the_repository_has_and_the_pack_has_not(self):
        with tempfile.TemporaryDirectory(prefix="package-check-") as tmp:
            repo = os.path.join(tmp, "repo")
            for p, b in FILES.items():
                full = os.path.join(repo, "game", p)
                os.makedirs(os.path.dirname(full), exist_ok=True)
                with open(full, "wb") as f:
                    f.write(b)
            for a in (["init", "-q"], ["add", "-A", "-f"]):
                subprocess.run(["git", "-C", repo, *a], check=True, capture_output=True)
            whole = {n.replace("/exported/0/", "/exported/77/"): h or b"\n" for n, h, _ in pc.repo_pack(repo, "linux")[1]}
            left = [n for n in whole if n.endswith("-main.scn") or n.endswith(".ctex") or n == "scripts/Main.cs"]
            self.assertEqual(6, len(left), left)   # the scene, the script, four textures

            def run(name, files):
                r = subprocess.run([sys.executable, "-I", os.path.join(REPO, "tools", "release", "package-check.py"), "--platform", "linux",
                                    "--repo", repo, export(os.path.join(tmp, name), pck_files=files)], capture_output=True, text=True)
                return r.returncode, [ln for ln in r.stdout.splitlines() if ln.startswith("FAIL")]
            self.assertEqual((0, []), run("whole", whole))
            rc, bad = run("part", {n: b for n, b in whole.items() if n not in left})
            self.assertEqual(1, rc)
            self.assertEqual(sorted(n.replace("/exported/77/", "/exported/0/") for n in left),
                             sorted(b.split("MS2Godot.pck:", 1)[1][:-len(": missing")] for b in bad))

    def test_the_preset_must_exist(self):
        with self.assertRaises(SystemExit):
            pc.preset_filters(PRESETS.replace('name="Windows"', 'name="Other"'), "windows")
        # the preset's own filters, not those of its [preset.N.options] section
        include, exclude = pc.preset_filters(PRESETS, "linux")
        self.assertEqual(["fonts/FiraSans-Regular.ttf", "fonts/OFL.txt", "ui/pad_prompts/License.txt"], include)
        self.assertIn("tests/*", exclude)

    def test_this_repository_predicts_a_pack_that_passes(self):
        bad, n, tracked = pc.predict_check(REPO, "linux")
        self.assertEqual([], bad)
        self.assertGreater(n, 100)
        self.assertGreater(tracked, n)

    def test_the_command_line_mode(self):
        out = io.StringIO()
        argv = sys.argv
        try:
            sys.argv = ["package-check.py", "--platform", "windows", "--predict", "--repo", REPO]
            with redirect_stdout(out):
                self.assertEqual(0, pc.main())
        finally:
            sys.argv = argv
        self.assertIn("predicted pack of", out.getvalue())
        self.assertIn(", OK", out.getvalue())


class WorkflowTest(unittest.TestCase):
    """The build server's jobs run with the rights they name, not with the repository's default ones."""

    def test_every_workflow_names_its_permissions(self):
        folder = os.path.join(REPO, ".github", "workflows")
        files = sorted(f for f in os.listdir(folder) if f.endswith((".yml", ".yaml")))
        self.assertGreaterEqual(len(files), 3, files)
        for name in files:
            with self.subTest(name):
                with open(os.path.join(folder, name), encoding="utf-8") as f:
                    text = f.read()
                block = re.search(r"^permissions:\n((?:  \S.*\n)+)", text, re.M)
                self.assertIsNotNone(block, name + " has no top level permissions block")
                self.assertEqual(["contents: read"], [l.strip() for l in block.group(1).splitlines()], name)


if __name__ == "__main__":
    unittest.main()
