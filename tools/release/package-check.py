#!/usr/bin/env python3
"""Checks that a client build holds only what we ship, and nothing of the game.

    python3 -I tools/release/package-check.py --platform linux|windows [--package] [--repo DIR] PATH...
    python3 -I tools/release/package-check.py --platform linux|windows --predict [--repo DIR]

PATH is an export folder (tools/release/export.sh), a package folder or a package archive (.tar.xz, .tar.gz, .zip).
An archive whose entries all sit in one top folder is read from inside that folder.

Every file must match the allow-list below; anything else fails until it is reviewed and added here. The Godot pack
(MS2Godot.pck) is read too, entry by entry, against its own allow-list. On top of the lists, and whatever a list
allows:
  - no game file: no file named or shaped like one of the client's packs (.m2d/.m2h), its Xml or Resource contents
    (xml, models, textures, sounds, movies, Flash movies, fonts) or its scripts;
  - no generated UI code (tools/hooks/check-generated.sh: a generated/ folder, *.ms2gen.cs, the "// <ms2-generated>"
    marker) and no compiled UI code (Ms2.UiCode.dll), which is made from the player's own Flash movies;
  - executables and libraries are what they say: PE images on Windows, ELF on Linux (a game file renamed to .dll fails),
    and the per-install UI code compiler (crossgen2/) is the one for the platform of the package;
  - every assembly and native library of the .NET folder is one the publish named in MS2Godot.deps.json, so the
    System.*/Microsoft.* name patterns cannot let in a file the build did not make;
  - nothing is missing: the executable, the pack, our assemblies, the per-install UI code compiler with the libraries it
    loads, every file MS2Godot.deps.json names and, with --repo, every entry the pack of that repository has (--predict);
  - no NVIDIA SDK file (nvsdk_ngx*, libnvidia-ngx*, nvngx_*): the DLSS SDK and its model libraries are never shipped,
    the player's own machine fetches them (docs/dlss-ray-reconstruction.md);
  - no CEF run-time file (libcef.so, chrome-sandbox, the .pak and V8 snapshot files...): the optional in-client web
    pages' Chromium Embedded Framework is fetched by webview/setup-webview.sh on the player's machine, never shipped;
  - archive entries are plain files with relative paths (no links, no absolute or ../ paths);
  - with --repo, every pack entry that is a project file comes from a file tracked in that repository's game/ folder.
--predict needs no export and no engine: it works out from the files tracked in DIR/game (default: this repository) which
entries the export puts in MS2Godot.pck (the preset's filters, and what Godot writes for scenes, resources and imported
files) and runs them through the same pack allow-list and game-file rules, so a new project file that the release pack
would carry but the list does not allow fails before the export does.
--package also asks for the licence files the release archive carries. Exit code 0 when every path passes, 1 when one
does not (each finding is printed), 2 on a usage error.
"""
import argparse
import fnmatch
import hashlib
import io
import json
import os
import re
import struct
import subprocess
import sys
import tarfile
import zipfile

# --- what we ship -----------------------------------------------------------------------------------------------------
# package root: the export's executables and pack, the licence files, and the .NET folder the export makes
ROOT = {
    "linux": ["MS2Godot.x86_64", "MS2Godot.pck"],
    "windows": ["MS2Godot.exe", "MS2Godot.console.exe", "MS2Godot.pck",
                # the Direct3D 12 runtime (Agility SDK) the Windows template ships beside it
                "D3D12Core.dll", "d3d12SDKLayers.dll"],
}
LICENCES = ["LICENSE.txt", "THIRD-PARTY-NOTICES.txt", "README.txt"]
# the optional denoiser setup of a release package (tools/release/package.py): our scripts and the plugin source, which
# fetch and build against NVIDIA's SDK on the player's machine. Exactly these files, and no NVIDIA one
DENOISER_SETUP = ["setup-denoiser.sh", "setup-denoiser.ps1", "sdk-pin.txt", "build.sh", "pt_denoiser_api.h",
                  "ngx/pt_denoiser_ngx.cpp", "ngx/LICENSE-EXCEPTION.txt"]
DENOISER_DIR = "denoiser-setup"
# the bundled niftools nif.xml (external/nifxml submodule, GPL-3.0, commit 970a6238218a106daaeb89a61bcda0eeaf9d08c4):
# pinned by exact path and SHA-256 so no game XML can slip in under its name; a package carrying it must also carry
# its GPL-3.0 LICENSE beside it and the entry in THIRD-PARTY-NOTICES.txt.
NIFXML_DIR = "nifxml"
NIFXML_FILES = ["nif.xml", "LICENSE"]
NIFXML_FILE = f"{NIFXML_DIR}/nif.xml"
NIFXML_LICENSE = f"{NIFXML_DIR}/LICENSE"
NIFXML_SHA256 = "d6b76a83ea5fbadd21da5f06348b236a1c43da6bb76d108a2e8b749c22618dd6"
NIFXML_NOTICE = ["https://github.com/niftools/nifxml", "970a6238218a106daaeb89a61bcda0eeaf9d08c4", "GPL-3.0"]
NIFXML_LICENSE_TEXT = ["GNU GENERAL PUBLIC LICENSE", "Version 3, 29 June 2007"]
# the optional in-client web pages of a Linux package (tools/release/package.py): the page renderer we build
# (engine/webhost), the CEF build it was made for (cef-pin.txt) and the script that fetches that build on the player's
# machine. Exactly these files when the folder is there (a package whose renderer build failed has none)
WEBVIEW = ["ms2-webhost", "cef-pin.txt", "setup-webview.sh"]
WEBVIEW_DIR = "webview"
# webview/ms2-webhost links CEF's C++ wrapper (BSD 3-clause): a package that holds it carries the licence's own text in
# THIRD-PARTY-NOTICES.txt; compared with the white space folded
CEF_NOTICE = ["Copyright (c) 2008-2020 Marshall A. Greenblatt. Portions Copyright (c) 2006-2009 Google Inc. All rights reserved.",
              "Neither the name of Google Inc. nor the name Chromium Embedded Framework nor the names of its contributors",
              "THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS \"AS IS\" AND ANY EXPRESS OR IMPLIED WARRANTIES",
              "EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE."]
# third-party code linked into a package's own binaries whose licence asks for its text in the notices: name -> phrases
# that must be there (white space folded). A link alone is not the text
LINKED_NOTICE = {
    "FAST noise (engine/patches)": [
        "Copyright (c) 2023 Electronic Arts Inc. All rights reserved.",
        "Redistributions in binary form must reproduce the above copyright notice",
        "Neither the name of Electronic Arts, Inc. (\"EA\") nor the names of its contributors",
        "THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS \"AS IS\" AND ANY EXPRESS OR IMPLIED WARRANTIES",
        "EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE."],
    "MIT": [
        "Copyright (c) 2014-present Godot Engine contributors (see AUTHORS.md).",
        "Copyright (c) 2007-2014 Juan Linietsky, Ariel Manzur.",
        "Copyright (c) .NET Foundation and Contributors",
        "Copyright (c) 2017 Milosz Krajewski",
        "Copyright (c) 2018 Mark Heath, Andrew Ward & Contributors",
        "The above copyright notice and this permission notice shall be included in all copies or substantial portions",
        "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED"],
}
LINKED_NOTICE_WINDOWS = {
    "Mesa NIR": ["Copyright (c) 2014 Connor Abbott", "Copyright (c) Microsoft Corporation"],
    "mingw-w64": ["Copyright (c) 2011 mingw-w64 project", "Neither the name of Lockless Inc. nor the names of its contributors",
                  "Copyright (c) 2009, 2010, 2011, 2012, 2013 by the mingw-w64 project"],
}
DATA_DIR = {"linux": "data_MS2Godot_linuxbsd_x86_64", "windows": "data_MS2Godot_windows_x86_64"}

# the .NET folder: the runtime (framework assemblies and native libraries), our assemblies and their packages
OURS = ["MS2Godot.dll", "MS2Godot.deps.json", "MS2Godot.runtimeconfig.json", "GodotSharp.dll",
        "Ms2.Formats.dll", "Ms2.Swf.dll", "Ms2.Net.dll", "Ms2.Audio.dll", "Ms2.Video.dll", "Ms2.Navigation.dll",
        "Ms2.Quest.dll", "Ms2.Avm2.dll", "Ms2.Ui.dll", "Ms2.UiGen.dll", "MS2Godot.r2r.dll"]
# the machine code of MS2Godot.dll, GodotSharp.dll and the Ms2 libraries in one image (game/MS2Godot.csproj): made after
# the deps file, and the runtime opens it beside those assemblies, which name it, so it is the one .NET file
# MS2Godot.deps.json leaves out
COMPOSITE = "MS2Godot.r2r.dll"
# named in MS2Godot.deps.json and left out by the publish: the debugger's second copy of mscordaccore.dll, whose name
# carries the build of the runtime
DEPS_NOT_SHIPPED = {"linux": [], "windows": ["mscordaccore_amd64_amd64_*.dll"]}
# NuGet packages our assemblies use (their licences are in THIRD-PARTY-NOTICES.txt); Microsoft.CodeAnalysis (Roslyn)
# falls under FRAMEWORK below
PACKAGES = ["Maple2.File.Parser.dll", "Maple2.File.IO.dll", "Maple2.File.Flat.dll", "Maple2.PacketLib.dll",
            "K4os.Compression.LZ4.dll", "NLayer.dll", "DotRecast.Core.dll", "DotRecast.Detour.dll",
            "DotRecast.Recast.dll"]
# Roslyn's translated messages, one folder per language
CULTURES = ["cs", "de", "es", "fr", "it", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-Hans", "zh-Hant"]
SATELLITE = ["Microsoft.CodeAnalysis.resources.dll", "Microsoft.CodeAnalysis.CSharp.resources.dll"]
FRAMEWORK = ["System.*.dll", "System.dll", "Microsoft.*.dll", "mscorlib.dll", "netstandard.dll", "WindowsBase.dll"]
NATIVE = {
    "linux": ["libcoreclr.so", "libclrjit.so", "libclrgc.so", "libclrgcexp.so", "libhostfxr.so", "libhostpolicy.so",
              "libmscordaccore.so", "libmscordbi.so", "libSystem.*.so", "libcoreclrtraceptprovider.so",
              "libMicrosoft.*.so", "createdump"],
    "windows": ["coreclr.dll", "clrjit.dll", "clrgc.dll", "clrgcexp.dll", "hostfxr.dll", "hostpolicy.dll",
                "mscordaccore.dll", "mscordaccore_amd64_amd64_*.dll", "mscordbi.dll", "mscorrc.dll", "clretwrc.dll",
                "msquic.dll", "Microsoft.DiaSymReader.Native.amd64.dll",
                "System.IO.Compression.Native.dll", "createdump.exe", "api-ms-win-*.dll", "ucrtbase.dll"],
}
# the ReadyToRun compiler (crossgen2/, game/MS2Godot.csproj) that compiles the per-install UI code on the player's machine:
# the tools/ folder of the Microsoft.NETCore.App.Crossgen2.<rid> package (10.0: a single-file compiler, its JIT
# interface and one JIT per target)
CROSSGEN2 = {
    "linux": ["crossgen2", "libjitinterface_x64.so", "libclrjit_*_x64.so"],
    "windows": ["crossgen2.exe", "jitinterface_x64.dll", "clrjit_*_x64.dll", "Microsoft.DiaSymReader.Native.amd64.dll"],
}
# of those, what compiling for the player's own machine loads; the other JITs are for targets the game never asks for
CROSSGEN2_NEED = {
    "linux": ["crossgen2", "libjitinterface_x64.so", "libclrjit_unix_x64_x64.so"],
    "windows": ["crossgen2.exe", "jitinterface_x64.dll", "clrjit_win_x64_x64.dll"],
}
# Open-source fonts shipped by us (OFL 1.1, licence next to the font); allowed inside MS2Godot.pck even though .ttf is in GAME_EXT
SHIPPED_FONTS = {"fonts/FiraSans-Regular.ttf", "fonts/OFL.txt"}
# Original project startup branding images (rendered from game/branding/src/*.svg, matching game/icon.svg; no game
# assets); allowed inside MS2Godot.pck for these exact paths even though .png is in GAME_EXT
SHIPPED_BRANDING = {
    "branding/ms2-cover.png",
    "branding/ms2-cover-nocube.png",
    "branding/ms2-cube-left-m.png",
    "branding/ms2-cube-right-s.png",
    "branding/ms2-cube-top-2.png",
}
# Pad button glyphs (Kenney Input Prompts, CC0 1.0, licence in game/ui/pad_prompts/License.txt; our own SVGs, no game
# assets): the licence and each glyph's .import go in the pack, and the texture Godot imports a glyph to is allowed only
# for the name of a glyph tracked under game/ui/pad_prompts (needs --repo; see pad_prompt_texture)
PAD_PROMPTS = "ui/pad_prompts/"
PAD_PROMPT_PCK = [PAD_PROMPTS + "License.txt", PAD_PROMPTS + "*/*.svg.import"]
# the Godot pack: the project's scenes, scripts (their paths only: dotnet/include_scripts_content=false), shaders and
# settings, and the files Godot writes for them
PCK = ["project.binary", ".godot/global_script_class_cache.cfg", ".godot/uid_cache.bin",
       ".godot/exported/*/export-*.scn", ".godot/exported/*/export-*.res",
       ".godot/imported/icon.svg-*.ctex",
       *[f".godot/imported/{os.path.basename(p)}-*.ctex" for p in sorted(SHIPPED_BRANDING)],
       "*.tscn.remap", "*.tres.remap", "*.cs", "*.uid", "*.gdshader", "*.gdshaderinc", "*.gdshader.remap",
       "*.gdshaderinc.remap", "*.tres", "*.res", "*.scn", "icon.svg", "icon.svg.import", "default_bus_layout.tres",
       "fonts/FiraSans-Regular.ttf", "fonts/OFL.txt",
       *sorted(SHIPPED_BRANDING),
       *[f"{p}.import" for p in sorted(SHIPPED_BRANDING)],
       *PAD_PROMPT_PCK]
# SIL OFL 1.1 Condition 2: a release package shipping Fira Sans Regular carries its copyright notice and full OFL 1.1 text
# in THIRD-PARTY-NOTICES.txt; compared with whitespace folded
OFL_NOTICE = ["Digitized data copyright 2012-2018: The Mozilla Foundation, Telefonica S.A., Carrois Corporate GbR and bBox Type GmbH.",
              "SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007",
              "1) Neither the Font Software nor any of its individual components, in Original or Modified Versions, may be sold by itself.",
              "5) The Font Software, modified or unmodified, in part or in whole, must be distributed entirely under this license",
              "THE FONT SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND"]

# test and probe scenes: the export presets leave them out (exclude_filter), and a pack holding one fails here
DEV_SCENES = ["tests/*", "audio_probe.tscn*", "net/Replay.tscn*", "ui/as3view.tscn*", "ui/viewer.tscn*", "ui/loadingshot.tscn*",
              "ui/native/native_widgets.tscn*"]

# --- what never ships -------------------------------------------------------------------------------------------------
GAME_EXT = {
    # packs and their contents (Xml.m2d, Resource/*.m2d)
    ".m2d", ".m2h", ".xml", ".nif", ".kf", ".kfm", ".nifcache", ".dds", ".tga", ".png", ".jpg", ".jpeg", ".bmp",
    ".tif", ".tiff", ".flat", ".emergent", ".swf", ".gfx", ".usm", ".ogg", ".wav", ".mp3", ".wem", ".bnk", ".fsb",
    ".fev", ".lua", ".luac", ".ttf", ".otf", ".ttc", ".fon", ".fnt", ".csv", ".ini", ".dat",
    # generated UI code and anything derived from the movies
    ".ms2gen.cs", ".abc", ".as",
}
GAME_NAMES = ["Ms2.UiCode*", "*.ms2gen.cs", "Xml.*", "Gfx.*", "Resource.*"]
# NVIDIA's DLSS SDK and its model libraries (nvsdk_ngx_s.lib, libnvsdk_ngx.a, libnvidia-ngx-dlssd.so.*, nvngx_dlssd.dll):
# licensed for the player's own machine, never in git, a package or a cache
NVIDIA_SDK = ["nvsdk_ngx*", "libnvsdk_ngx*", "libnvidia-ngx*", "nvngx_*"]
# file heads of game files: pack headers, NIF, DDS, Flash/Scaleform movies, CRI movies, fonts, Lua bytecode
GAME_MAGIC = [b"MS2F", b"NS2F", b"OS2F", b"PS2F", b"Gamebryo File Format", b"DDS ", b"FWS", b"CWS", b"ZWS",
              b"GFX", b"CFX", b"CRID", b"OTTO", b"ttcf", b"\x1bLua", b"<?xml"]
# CEF's run-time files (a CEF build's Release/ and Resources/ folders): setup-webview.sh fetches them, never a package
CEF_FILES = ["libcef*", "chrome-sandbox", "chrome_*_percent.pak", "resources.pak", "v8_context_snapshot.bin",
             "snapshot_blob.bin", "icudtl.dat", "libvk_swiftshader*", "vk_swiftshader_icd.json", "libvulkan.so*",
             "libegl.so*", "libglesv2.so*"]
GENERATED_MARK = b"// <ms2-generated>"
PE, ELF = b"MZ", b"\x7fELF"


class Entry:
    def __init__(self, path, size, read):
        self.path, self.size, self._read = path, size, read

    def head(self, n=64):
        return self._read(n)

    def data(self):
        return self._read(None)


def entries(path):
    """(relative path, Entry) for every file of an export folder or archive."""
    if os.path.isdir(path):
        out = []
        for d, dirs, files in os.walk(path):
            dirs.sort()
            for f in sorted(files):
                full = os.path.join(d, f)
                rel = os.path.relpath(full, path).replace(os.sep, "/")

                def rd(n, full=full):
                    with open(full, "rb") as fh:
                        return fh.read() if n is None else fh.read(n)
                out.append(Entry(rel, os.path.getsize(full), rd))
        return out
    if zipfile.is_zipfile(path):
        z = zipfile.ZipFile(path)
        out = []
        for i in z.infolist():
            if i.is_dir():
                continue

            def rd(n, i=i):
                with z.open(i) as fh:
                    return fh.read() if n is None else fh.read(n)
            out.append(Entry(i.filename, i.file_size, rd))
            mode = i.external_attr >> 16
            if i.create_system == 3 and mode & 0o170000 not in (0, 0o100000):
                out[-1].link = True  # a Unix symlink or special file stored in the zip
        return strip_top(out)
    if tarfile.is_tarfile(path):
        t = tarfile.open(path)
        out = []
        for m in t.getmembers():
            if m.isdir():
                continue
            if not m.isfile():
                out.append(Entry(m.name, 0, lambda n: b""))
                out[-1].link = True
                continue

            def rd(n, m=m):
                fh = t.extractfile(m)
                return fh.read() if n is None else fh.read(n)
            out.append(Entry(m.name, m.size, rd))
        return strip_top(out)
    raise SystemExit(f"package-check: {path}: not a folder, zip or tar archive")


def strip_top(es):
    for e in es:
        while e.path.startswith("./"):
            e.path = e.path[2:]
        name = e.path.replace("\\", "/")
        if name.startswith("/") or (len(name) > 1 and name[1] == ":") or ".." in name.split("/"):
            e.unsafe = True  # would unpack outside the package folder
    tops = {e.path.split("/", 1)[0] for e in es}
    if len(tops) == 1 and all("/" in e.path for e in es):
        for e in es:
            e.path = e.path.split("/", 1)[1]
    return es


def pck_entries(data):
    """(path, offset, size) of each file in a Godot pack (format 2 or 3)."""
    if data[:4] != b"GDPC":
        raise ValueError("not a Godot pack (no GDPC header)")
    # core/io/file_access_pack.cpp: magic, format, engine major/minor/patch, flags, file base, then (format 3 and 4)
    # the directory offset, or (format 2) 16 reserved words and the directory
    version, _, _, _, flags = struct.unpack_from("<5I", data, 4)
    if version not in (2, 3, 4):
        raise ValueError(f"pack format {version} is not read here")
    if flags & 1:
        raise ValueError("the pack directory is encrypted")
    if flags & 4:
        raise ValueError("a sparse pack (its files lie outside it)")
    file_base, = struct.unpack_from("<Q", data, 24)
    if version >= 3:
        p, = struct.unpack_from("<Q", data, 32)
    else:
        p = 32 + 16 * 4
    count, = struct.unpack_from("<I", data, p)
    p += 4
    out = []
    for _ in range(count):
        n, = struct.unpack_from("<I", data, p)
        p += 4
        name = data[p:p + n].rstrip(b"\0").decode("utf-8")
        p += n
        off, size = struct.unpack_from("<QQ", data, p)
        fflags, = struct.unpack_from("<I", data, p + 32)
        p += 16 + 16 + 4  # offset, size, md5, flags
        if fflags & 1:
            raise ValueError(f"{name}: encrypted, cannot be checked")
        if fflags & 4:
            raise ValueError(f"{name}: a delta of a file outside the pack")
        if fflags & 2:
            continue  # removes a file of an earlier pack
        if off + size > len(data) - file_base:
            raise ValueError(f"{name}: lies past the end of the pack")
        if name.startswith("res://"):
            name = name[6:]
        out.append((name, file_base + off, size))
    return out


def match(name, pats):
    return any(fnmatch.fnmatchcase(name, p) for p in pats)


def game_like(path, head, allow_ext=()):
    """Why a file looks like a game file or generated UI code, else None."""
    low = path.lower()
    base = low.rsplit("/", 1)[-1]
    parts = path.split("/")
    if match(base, NVIDIA_SDK):
        return "an NVIDIA SDK file (the DLSS SDK is fetched on the player's machine, never shipped)"
    if match(base, CEF_FILES):
        return "a CEF file (setup-webview.sh fetches CEF on the player's machine, never shipped)"
    if "generated" in parts[:-1]:
        return "in a generated/ folder (generated UI code)"
    for ext in GAME_EXT:
        if ext not in allow_ext and low.endswith(ext):
            return f"a {ext} file (game data or derived from it)"
    if match(path.rsplit("/", 1)[-1], GAME_NAMES) or match(base, [n.lower() for n in GAME_NAMES]):
        return "named like a game pack or the compiled UI code"
    if head.startswith(GENERATED_MARK):
        return "generated UI code (the // <ms2-generated> marker)"
    for m in GAME_MAGIC:
        if head.startswith(m):
            return f"starts like a game file ({m[:8]!r})"
    if truetype(head):
        return "a TrueType font"
    return None


def truetype(head):
    """A TrueType table directory: version 1.0, a table count and the search range that goes with it."""
    if len(head) < 12 or head[:4] != b"\x00\x01\x00\x00":
        return False
    tables, search = struct.unpack_from(">HH", head, 4)
    return 1 <= tables <= 64 and search == 16 * (1 << (tables.bit_length() - 1))


def check(path, platform, package, tracked, expected=None):
    """(findings, number of files) of an export folder or archive. tracked: the files of game/ (a pack entry must be one of
    them); expected: the names of the entries the pack must hold (predict_pack)."""
    bad = []
    es = entries(path)
    data_dir = DATA_DIR[platform]
    binary = PE if platform == "windows" else ELF
    seen = set()
    dotnet, deps, notices = [], None, None
    has_ofl_font = False
    for e in es:
        if getattr(e, "unsafe", False):
            bad.append(f"{e.path}: an absolute or ../ path")
            continue
        if getattr(e, "link", False):
            bad.append(f"{e.path}: a link or special file")
            continue
        seen.add(e.path)
        head = e.head(64)
        if package and e.path == NIFXML_FILE:
            digest = hashlib.sha256(e.data()).hexdigest()
            if digest != NIFXML_SHA256:
                bad.append(f"{e.path}: SHA-256 does not match the pinned nif.xml (got {digest[:12]}..., want {NIFXML_SHA256[:12]}...)")
                continue
            why = None
        else:
            why = game_like(e.path, head)
        if why:
            bad.append(f"{e.path}: {why}")
            continue
        parts = e.path.split("/")
        name = parts[-1]
        if len(parts) == 1:
            ok = name in ROOT[platform] or (package and name in LICENCES)
        elif package and parts[0] == DENOISER_DIR and "/".join(parts[1:]) in DENOISER_SETUP:
            ok = True
        elif package and parts[0] == NIFXML_DIR and len(parts) == 2 and name in NIFXML_FILES:
            ok = True
        elif package and platform == "linux" and parts[0] == WEBVIEW_DIR and len(parts) == 2 and name in WEBVIEW:
            ok = True
        elif parts[0] == data_dir and len(parts) == 2:
            ok = match(name, OURS + PACKAGES + FRAMEWORK + NATIVE[platform])
        elif parts[0] == data_dir and len(parts) == 3 and parts[1] == "crossgen2":
            ok = match(name, CROSSGEN2[platform])
        elif parts[0] == data_dir and len(parts) == 3 and parts[1] in CULTURES:
            ok = name in SATELLITE
        else:
            ok = False
        if not ok:
            bad.append(f"{e.path}: not on the allow-list (tools/release/package-check.py)")
            continue
        if parts[0] == data_dir and parts[1] != "crossgen2" and not name.endswith(".json"):
            dotnet.append(e.path)
        elif e.path == f"{data_dir}/MS2Godot.deps.json":
            deps = e
        elif e.path == "THIRD-PARTY-NOTICES.txt":
            notices = e
        elif e.path == NIFXML_LICENSE:
            lic_text = " ".join(e.data().decode("utf-8", "replace").split())
            if not all(" ".join(n.split()) in lic_text for n in NIFXML_LICENSE_TEXT):
                bad.append(f"{e.path}: not the GPL-3.0 licence text")
        low = name.lower()
        if low.endswith((".dll", ".exe")) and not head.startswith(PE):
            bad.append(f"{e.path}: not a PE image")
        elif (low.endswith(".so") or name in ("MS2Godot.x86_64", "createdump", "crossgen2", "ms2-webhost")) and not head.startswith(ELF):
            bad.append(f"{e.path}: not an ELF image")
        elif low.endswith(".json"):
            try:
                json.loads(e.data())
            except ValueError:
                bad.append(f"{e.path}: not JSON")
        if name == "MS2Godot.pck":
            pck_bad, pck_has_font = check_pck(e, tracked, expected)
            bad += pck_bad
            has_ofl_font |= pck_has_font
    exe = "MS2Godot.exe" if platform == "windows" else "MS2Godot.x86_64"
    need_named = []
    if deps is not None:
        named = deps_assets(deps)
        if named is None:
            bad.append(f"{deps.path}: no targets with the files of the publish")
        else:
            bad += [f"{p}: not named in MS2Godot.deps.json (not made by the publish)" for p in dotnet
                    if p[len(data_dir) + 1:] not in named and p[len(data_dir) + 1:] != COMPOSITE]
            need_named = [f"{data_dir}/{n}" for n in sorted(named) if not match(n, DEPS_NOT_SHIPPED[platform])]
    need = [exe, "MS2Godot.pck", *[f"{data_dir}/{n}" for n in OURS],
            *[f"{data_dir}/crossgen2/{n}" for n in CROSSGEN2_NEED[platform]]]
    need += [n for n in need_named if n not in need]
    if package:
        need += LICENCES + [f"{DENOISER_DIR}/{f}" for f in DENOISER_SETUP] + [f"{NIFXML_DIR}/{f}" for f in NIFXML_FILES]
    webview = [f"{WEBVIEW_DIR}/{f}" for f in WEBVIEW]
    if any(n in seen for n in webview):   # the web pages' folder is optional, but whole
        need += webview
        if notices is not None:
            text = " ".join(notices.data().decode("utf-8", "replace").split())
            if not all(" ".join(n.split()) in text for n in CEF_NOTICE):
                bad.append("THIRD-PARTY-NOTICES.txt: no CEF wrapper licence text (webview/ms2-webhost links it)")
    if package and has_ofl_font and notices is not None:
        text = " ".join(notices.data().decode("utf-8", "replace").split())
        if not all(" ".join(n.split()) in text for n in OFL_NOTICE):
            bad.append("THIRD-PARTY-NOTICES.txt: no SIL OFL 1.1 licence text (MS2Godot.pck ships Fira Sans Regular)")
    if package and notices is not None:
        text = " ".join(notices.data().decode("utf-8", "replace").split())
        if not all(" ".join(n.split()) in text for n in NIFXML_NOTICE):
            bad.append("THIRD-PARTY-NOTICES.txt: no nifxml GPL-3.0 licence notice (nifxml/nif.xml is bundled)")
        for part, phrases in {**LINKED_NOTICE, **(LINKED_NOTICE_WINDOWS if platform == "windows" else {})}.items():
            if not all(" ".join(n.split()) in text for n in phrases):
                bad.append(f"THIRD-PARTY-NOTICES.txt: no {part} licence text (linked into the build)")
    bad += [f"{n}: missing" for n in need if n not in seen]
    # the compiler must run where the package runs: a Windows export made on Linux ships the Linux compiler
    other = f"{data_dir}/crossgen2/" + ("crossgen2" if platform == "windows" else "crossgen2.exe")
    if other in seen:
        bad.append(f"{other}: the per-install UI code compiler of the other platform")
    return bad, len(es)


def deps_assets(e):
    """The files MS2Godot.deps.json names: runtime and native file names, and <culture>/<name> of the satellites."""
    try:
        d = json.loads(e.data())
        out = set()
        for target in d["targets"].values():
            for lib in target.values():
                for kind in ("runtime", "native"):
                    out.update(p.rsplit("/", 1)[-1] for p in lib.get(kind, {}))
                for p, v in lib.get("resources", {}).items():
                    out.add(f"{v['locale']}/{p.rsplit('/', 1)[-1]}")
        return out
    except (ValueError, KeyError, TypeError, AttributeError):
        return None


def pad_prompt_texture(name, tracked):
    """.godot/imported/<glyph>.svg-<path hash>.ctex of a glyph tracked under game/ui/pad_prompts/ (two sets share a
    file name, the hash tells them apart); without the tracked list no such texture passes."""
    pre = ".godot/imported/"
    if tracked is None or not name.startswith(pre) or not name.endswith(".ctex"):
        return False
    base = name[len(pre):].rsplit("-", 1)[0]
    return base.endswith(".svg") and any(p.startswith(PAD_PROMPTS) and p.rsplit("/", 1)[-1] == base for p in tracked)


def pack_entry_finding(name, head, body, tracked):
    """Why one pack entry fails the pack allow-list and the game-file rules, else None. body() is the entry's contents
    (read only for a script, to look for the generated-code marker)."""
    if name in SHIPPED_FONTS:
        why = None
    elif name in SHIPPED_BRANDING:
        why = game_like(name, head, allow_ext=(".png",))
    else:
        why = game_like(name, head)
    if why:
        return why
    if match(name, DEV_SCENES):
        return "a test or probe scene (the export presets leave these out)"
    if not match(name, PCK) and not pad_prompt_texture(name, tracked):
        return "not on the pack allow-list (tools/release/package-check.py)"
    if name.endswith(".cs") and GENERATED_MARK in body():
        return "generated UI code"
    if tracked is not None and not name.startswith(".godot/") and name != "project.binary":
        src = name[:-len(".remap")] if name.endswith(".remap") else name[:-len(".import")] if name.endswith(".import") else name
        if src not in tracked:
            return "not a file tracked in game/"
    return None


def pack_name(name):
    """A pack entry's name without the export's own folder under .godot/exported/, which no repository file tells."""
    return re.sub(r"^\.godot/exported/[^/]+/", f".godot/exported/{EXPORT_DIR_HASH}/", name)


def check_pck(e, tracked, expected=None):
    data = e.data()
    try:
        files = pck_entries(data)
    except (ValueError, struct.error) as x:
        return [f"{e.path}: {x}"], False
    bad = []
    has_font = False
    for name, off, size in files:
        head = data[off:off + min(size, 64)]
        if name == "fonts/FiraSans-Regular.ttf":
            has_font = True
        why = pack_entry_finding(name, head, lambda off=off, size=size: data[off:off + size], tracked)
        if why:
            bad.append(f"{e.path}:{name}: {why}")
    if expected is not None:
        have = {pack_name(name) for name, _, _ in files}
        bad += [f"{e.path}:{n}: missing" for n in sorted(expected) if pack_name(n) not in have]
    elif not any(name == "project.binary" for name, _, _ in files):
        bad.append(f"{e.path}:project.binary: missing")
    print(f"  {e.path}: {len(files)} entries")
    return bad, has_font


# --- the pack a release export would make, from the repository alone -------------------------------------------------
PRESET = {"linux": "Linux", "windows": "Windows"}
IMPORT_EXT = {  # source extension -> the extension of the file Godot imports it to
    ".png": ".ctex", ".jpg": ".ctex", ".jpeg": ".ctex", ".webp": ".ctex", ".bmp": ".ctex", ".tga": ".ctex",
    ".svg": ".ctex", ".exr": ".ctex", ".hdr": ".ctex", ".dds": ".ctex", ".wav": ".sample", ".ogg": ".oggvorbisstr",
    ".mp3": ".mp3str", ".ttf": ".fontdata", ".otf": ".fontdata", ".woff": ".fontdata", ".woff2": ".fontdata",
    ".glb": ".scn", ".gltf": ".scn", ".obj": ".mesh",
}
SCENE_EXT = {".tscn": ".scn", ".scn": ".scn", ".tres": ".res", ".res": ".res"}   # exported as a binary resource, plus a .remap
RAW_RESOURCE_EXT = (".gdshader", ".gdshaderinc", ".cs", ".gd")                   # stored as they are
NO_PACK_FILES = ("project.godot", "export_presets.cfg", ".gdignore")             # settings Godot rewrites or never exports
EXPORT_DIR_HASH = "0"   # stands for the folder name under .godot/exported/, which depends on the export (pack_name)


def preset_filters(presets_text, platform):
    """(include filters, exclude filters) of the platform's export preset."""
    block, cur = {}, None
    for line in presets_text.splitlines():
        line = line.strip()
        if line.startswith("[preset.") and "." not in line[len("[preset."):-1]:
            cur = {}
        elif line.startswith("["):
            cur = None
        elif cur is not None and "=" in line:
            k, v = line.split("=", 1)
            cur[k.strip()] = v.strip().strip('"')
            if k.strip() == "name":
                block[v.strip().strip('"')] = cur
    p = block.get(PRESET[platform])
    if p is None:
        raise SystemExit(f"package-check: no {PRESET[platform]} export preset in game/export_presets.cfg")
    split = lambda t: [f.strip() for f in t.split(",") if f.strip()]
    return split(p.get("include_filter", "")), split(p.get("exclude_filter", ""))


def filter_match(path, filters):
    """Godot's export filters: a glob over the project path (a * crosses folders), case-insensitive."""
    low = path.lower()
    return any(fnmatch.fnmatchcase(low, f.lower()) or fnmatch.fnmatchcase("res://" + low, f.lower()) or
               fnmatch.fnmatchcase("res://" + low, "res://" + f.lower()) for f in filters)


def import_dests(import_text):
    """(importer, dest_files without the res:// prefix) of a .import file."""
    importer, dests = None, []
    for line in import_text.splitlines():
        if line.startswith("importer="):
            importer = line.split("=", 1)[1].strip().strip('"')
        elif line.startswith("dest_files="):
            dests = [d.strip().strip('"')[len("res://"):] for d in line.split("=", 1)[1].strip().strip("[]").split(",")
                     if d.strip().strip('"').startswith("res://")]
    return importer, dests


def predict_pack(tracked, presets_text, platform, read):
    """[(pack entry name, head bytes, body bytes)] of the pack the export of <platform> makes from the files tracked in
    game/ (paths relative to game/); read(path) returns the contents of a tracked file. Scenes and resources become
    <path>.remap plus .godot/exported/<hash>/export-<md5 of the res:// path>-<name>.scn|res; an imported file becomes its
    .import and the dest files the .import (or, without a tracked one, the importer's default) names, and the source only
    when the project settings name it; scripts and shaders are stored as they are; the include filter adds files that
    are not resources. Test and probe scenes, and what the preset excludes, are left out."""
    include, exclude = preset_filters(presets_text, platform)
    ignored = [p[:-len(".gdignore")] for p in tracked if p.endswith(".gdignore")]
    proj = read("project.godot").decode("utf-8", "replace") if "project.godot" in tracked else ""
    named = {m for m in (x.group(1) for x in re.finditer(r'res://([^"\\]+)', proj)) if m in tracked}
    out = {}

    def add(name, head=b"", body=None):
        out[name] = (head, body if body is not None else head)

    add("project.binary", b"ECFG")
    add(".godot/global_script_class_cache.cfg", b"[]")
    add(".godot/uid_cache.bin", b"\0\0\0\0")
    for path in sorted(tracked):
        if path.split("/")[-1] in NO_PACK_FILES or any(path.startswith(d) for d in ignored) or path.endswith(".import"):
            continue
        ext = os.path.splitext(path)[1].lower()
        raw = filter_match(path, include) or path in named
        if filter_match(path, exclude):
            continue
        h = hashlib.md5(("res://" + path).encode()).hexdigest()
        stem = os.path.splitext(path.rsplit("/", 1)[-1])[0]
        if ext in SCENE_EXT:
            add(path + ".remap", b"[remap]\n")
            add(f".godot/exported/{EXPORT_DIR_HASH}/export-{h}-{stem}{SCENE_EXT[ext]}", b"RSCC")
        elif ext in RAW_RESOURCE_EXT or (raw and ext not in IMPORT_EXT):
            body = read(path)
            add(path, body[:64], body)
        elif ext in IMPORT_EXT:
            imp = path + ".import"
            importer, dests = import_dests(read(imp).decode("utf-8", "replace")) if imp in tracked else (None, [])
            if importer in ("keep", "skip"):
                pass
            else:
                add(imp, read(imp)[:64] if imp in tracked else b"[remap]\n")
                for d in dests or [f".godot/imported/{path.rsplit('/', 1)[-1]}-{h}{IMPORT_EXT[ext]}"]:
                    add(d, b"GST2")
            if raw:
                add(path, read(path)[:64])
    return [(n, h, b) for n, (h, b) in sorted(out.items())]


def repo_pack(repo, platform):
    """(the files tracked in the repository's game/, predict_pack of them)."""
    ls = subprocess.run(["git", "-C", repo, "ls-files", "-z", "--", "game"], capture_output=True, check=True)
    tracked = {p[len("game/"):] for p in ls.stdout.decode("utf-8").split("\0") if p}

    def read(p):
        with open(os.path.join(repo, "game", p), "rb") as fh:
            return fh.read()
    return tracked, predict_pack(tracked, read("export_presets.cfg").decode("utf-8"), platform, read)


def predict_check(repo, platform):
    """(findings, number of predicted pack entries, number of tracked game files) of the pack the repository would make."""
    tracked, pack = repo_pack(repo, platform)
    bad = []
    for name, head, body in pack:
        why = pack_entry_finding(name, head, lambda body=body: body, tracked)
        if why:
            bad.append(f"MS2Godot.pck (predicted):{name}: {why}")
    return bad, len(pack), len(tracked)


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--platform", required=True, choices=["linux", "windows"])
    ap.add_argument("--package", action="store_true", help="a release package: the licence files must be there")
    ap.add_argument("--repo", help="the repository the build was made from: pack entries must be tracked in its game/, and none may be missing")
    ap.add_argument("--predict", action="store_true",
                    help="no export: predict the pack from the tracked game/ files and check that")
    ap.add_argument("paths", nargs="*")
    a = ap.parse_args()
    if a.predict:
        if a.paths or a.package:
            ap.error("--predict takes no PATH and no --package")
        bad, n, tracked = predict_check(a.repo or os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."), a.platform)
        for b in bad:
            print(f"FAIL {b}")
        print(f"package-check: predicted pack of {tracked} tracked game/ files: {n} entries, {'FAIL ' + str(len(bad)) if bad else 'OK'}")
        return 1 if bad else 0
    if not a.paths:
        ap.error("PATH required (or --predict)")
    tracked, expected = None, None
    if a.repo:
        tracked, pack = repo_pack(a.repo, a.platform)
        expected = {name for name, _, _ in pack}
    rc = 0
    for p in a.paths:
        bad, n = check(p, a.platform, a.package, tracked, expected)
        for b in bad:
            print(f"FAIL {p}: {b}")
        print(f"package-check: {p}: {n} files, {'FAIL ' + str(len(bad)) if bad else 'OK'}")
        rc |= 1 if bad else 0
    return rc


if __name__ == "__main__":
    sys.exit(main())
