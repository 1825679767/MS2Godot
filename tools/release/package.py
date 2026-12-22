#!/usr/bin/env python3
"""Makes the release archive of one client export.

    python3 tools/release/package.py <linux|windows> <export dir> <out dir> <short sha>

The archive is <out dir>/MS2Godot-<short sha>-<platform>-x86_64.tar.xz (Linux, keeps the executable bits) or .zip
(Windows). It holds a single folder of the same name: the export (tools/release/export.sh), LICENSE.txt,
THIRD-PARTY-NOTICES.txt, README.txt (which names the GC: Satori, or stock when MS2_GC=stock; and webview/ only when
it is in the package), and nifxml/
(niftools nif.xml and its GPL-3.0 LICENSE from external/nifxml). It also holds the
denoiser-setup/ folder: our scripts that fetch NVIDIA's DLSS SDK on the player's machine and build the optional Ray
Reconstruction plugin (docs/dlss-ray-reconstruction.md), with the plugin source. No NVIDIA file goes in. A Linux
package also holds the webview/ folder when MS2_WEBHOST names a built page renderer (engine/webhost/build.sh): the
renderer, its CEF pin and setup-webview.sh, which fetches CEF on the player's machine for the optional in-client web
pages. No CEF file goes in. Prints the archive path. tools/release/package-check.py checks the result.
"""
import io
import os
import sys
import tarfile
import zipfile

# the GC the export ran with (MS2_GC, as for tools/release/export.sh)
GC_SATORI = """This build runs on the Satori garbage collector. The GC is chosen when the build is made, so the build cannot switch
to the stock .NET GC. No stock-GC build is published; to get one, build the client from source with MS2_GC=stock
(docs/satori-gc.md)."""
GC_STOCK = """This build runs on the stock .NET garbage collector: the Satori GC files could not be fetched when it was made
(docs/satori-gc.md)."""
# the web pages paragraph of README.txt: the setup script is named only in a package that holds webview/
WEB_PAGES = """The game's web pages (the web browser, notice and visitors book windows) open in your system browser."""
WEB_PAGES_SETUP = """Optional: the game's web pages (the web browser, notice and visitors book windows) open in your system browser. To
show them inside the game, run webview/setup-webview.sh: it downloads the Chromium Embedded Framework (about 330 MB,
checked against a pinned SHA-256) into the game's user folder. It needs a system that lets programs make user
namespaces (Chromium's sandbox); the pages never run without the sandbox. webview/setup-webview.sh --uninstall removes
it again."""
HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
# denoiser-setup/: engine/denoiser files, same relative layout so build.sh runs unchanged. The list is the allow-list of
# tools/release/package-check.py (DENOISER_SETUP); the scripts are programs.
DENOISER_SETUP = ["setup-denoiser.sh", "setup-denoiser.ps1", "sdk-pin.txt", "build.sh", "pt_denoiser_api.h",
                  "ngx/pt_denoiser_ngx.cpp", "ngx/LICENSE-EXCEPTION.txt"]
# nifxml/: niftools nif.xml and its GPL-3.0 licence from the external/nifxml submodule (package-check.py's NIFXML_FILES)
NIFXML_FILES = ["nif.xml", "LICENSE"]
# webview/ (Linux): engine/webhost files beside the built renderer; package-check.py's WEBVIEW is the whole folder
WEBVIEW_SETUP = ["cef-pin.txt", "setup-webview.sh"]


def main():
    if len(sys.argv) != 5 or sys.argv[1] not in ("linux", "windows"):
        print(__doc__, file=sys.stderr)
        return 2
    platform, export, out, sha = sys.argv[1:]
    name = f"MS2Godot-{sha}-{platform}-x86_64"
    exe = "MS2Godot.exe" if platform == "windows" else "MS2Godot.x86_64"
    if not os.path.isfile(os.path.join(export, exe)):
        print(f"package.py: {export}: no {exe}", file=sys.stderr)
        return 1
    with open(os.path.join(HERE, "package-readme.txt"), encoding="utf-8") as f:
        readme = f.read().replace("@SHA@", sha).replace("@PLATFORM@", platform.capitalize()).replace("@EXE@", exe)
    readme = readme.replace("@GC@", GC_STOCK if os.environ.get("MS2_GC") == "stock" else GC_SATORI)
    host = os.environ.get("MS2_WEBHOST", "") if platform == "linux" else ""
    readme = readme.replace("@WEBVIEW@", WEB_PAGES_SETUP if host else WEB_PAGES)
    texts = {"LICENSE.txt": open(os.path.join(REPO, "LICENSE"), "rb").read(),
             "THIRD-PARTY-NOTICES.txt": open(os.path.join(HERE, "THIRD-PARTY-NOTICES.txt"), "rb").read(),
             "README.txt": readme.encode("utf-8")}
    if platform == "windows":  # the Windows text files read best with CRLF line ends
        texts = {k: v.replace(b"\r\n", b"\n").replace(b"\n", b"\r\n") for k, v in texts.items()}
    # nifxml/ stays LF on every platform so nifxml/nif.xml matches its pinned SHA-256 in package-check.py even when a
    # Windows checkout applies external/nifxml/.gitattributes (*.xml text)
    for rel in NIFXML_FILES:
        full = os.path.join(REPO, "external", "nifxml", rel)
        if not os.path.isfile(full):
            print(f"package.py: {full}: missing (run git submodule update --init external/nifxml)", file=sys.stderr)
            return 1
        with open(full, "rb") as f:
            texts[f"nifxml/{rel}"] = f.read().replace(b"\r\n", b"\n")
    files = []
    for d, dirs, fs in os.walk(export):
        dirs.sort()
        for f in sorted(fs):
            full = os.path.join(d, f)
            files.append((full, os.path.relpath(full, export).replace(os.sep, "/")))
    setup = []
    for rel in DENOISER_SETUP:
        full = os.path.join(REPO, "engine", "denoiser", rel)
        if not os.path.isfile(full):
            print(f"package.py: {full}: missing", file=sys.stderr)
            return 1
        setup.append((full, f"denoiser-setup/{rel}"))
    if host:
        for full, rel in [(host, "ms2-webhost")] + [(os.path.join(REPO, "engine", "webhost", r), r) for r in WEBVIEW_SETUP]:
            if not os.path.isfile(full):
                print(f"package.py: {full}: missing", file=sys.stderr)
                return 1
            setup.append((full, f"webview/{rel}"))
    os.makedirs(out, exist_ok=True)
    if platform == "windows":
        path = os.path.join(out, name + ".zip")
        with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
            for full, rel in files:
                z.write(full, f"{name}/{rel}")
            for full, rel in setup:
                z.write(full, f"{name}/{rel}")
            for k, v in texts.items():
                z.writestr(f"{name}/{k}", v)
    else:
        path = os.path.join(out, name + ".tar.xz")
        with tarfile.open(path, "w:xz") as t:
            for full, rel in files:
                with open(full, "rb") as f:
                    program = f.read(4) == b"\x7fELF" and not rel.endswith(".so")
                ti = t.gettarinfo(full, f"{name}/{rel}")
                ti.uid = ti.gid = 0
                ti.uname = ti.gname = ""
                # Godot's export copies the .NET folder without the executable bits; the programs in it (createdump,
                # crossgen2) get them back here, so a read-only install can still run the per-install compile
                ti.mode = 0o755 if program else 0o644
                with open(full, "rb") as f:
                    t.addfile(ti, f)
            for full, rel in setup:
                ti = t.gettarinfo(full, f"{name}/{rel}")
                ti.uid = ti.gid = 0
                ti.uname = ti.gname = ""
                ti.mode = 0o755 if rel.endswith((".sh", "/ms2-webhost")) else 0o644
                with open(full, "rb") as f:
                    t.addfile(ti, f)
            for k, v in texts.items():
                ti = tarfile.TarInfo(f"{name}/{k}")
                ti.size, ti.mode = len(v), 0o644
                t.addfile(ti, io.BytesIO(v))
    print(path)
    return 0


if __name__ == "__main__":
    sys.exit(main())
