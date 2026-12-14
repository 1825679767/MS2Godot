#!/usr/bin/env python3
"""Self-test of engine/webhost/setup-webview.sh: the optional in-client web pages' CEF download and install.

No network and no CEF: the "CEF build" is a small tar.bz2 of dummy files served from a local folder through a file:// URL,
with its own pin file. CI never downloads the real archive. Run: python3 tools/release/test_setup_webview.py
"""
import hashlib
import io
import os
import re
import shutil
import subprocess
import tarfile
import tempfile
import unittest
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
WEB = REPO / "engine" / "webhost"
VERSION = "1.2.3+gabc+chromium-4.5"
TOP = f"cef_binary_{VERSION}_linux64_minimal"
NAME = TOP + ".tar.bz2"
MARKER = ".made-by-setup-webview"


def sha(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def archive(members: dict, links: dict = None) -> bytes:
    """A tar.bz2 of {path: bytes} (and {path: link target} symlinks) under the archive's top folder."""
    buf = io.BytesIO()
    with tarfile.open(fileobj=buf, mode="w:bz2") as t:
        for path, data in members.items():
            info = tarfile.TarInfo(f"{TOP}/{path}")
            info.size = len(data)
            info.mode = 0o644
            t.addfile(info, io.BytesIO(data))
        for path, target in (links or {}).items():
            info = tarfile.TarInfo(f"{TOP}/{path}")
            info.type = tarfile.SYMTYPE
            info.linkname = target
            t.addfile(info)
    return buf.getvalue()


FILES = {
    "Release/libcef.so": b"not really a library\n",
    "Release/chrome-sandbox": b"setuid helper\n",
    "Release/v8_context_snapshot.bin": b"snapshot\n",
    "Resources/icudtl.dat": b"icu\n",
    "Resources/locales/en-US.pak": b"strings\n",
    "LICENSE.txt": b"FAKE CEF LICENCE\n",
    "CREDITS.html": b"<p>credits</p>\n",
    "include/cef_app.h": b"// a header the install does not need\n",
    "README.txt": b"readme\n",
}


class SetupScript(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp(prefix="setup-webview-test-"))
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        # the package layout: <game>/webview/{setup-webview.sh,cef-pin.txt,ms2-webhost}
        self.webview = self.tmp / "game" / "webview"
        self.webview.mkdir(parents=True)
        shutil.copy(WEB / "setup-webview.sh", self.webview / "setup-webview.sh")
        self.served = self.tmp / "served"
        self.served.mkdir()
        self.serve(archive(FILES, {"Release/escape": "/etc/passwd"}))
        self.data = self.tmp / "data"
        self.cef = self.data / "cef"
        self.dest = self.cef / VERSION

    def serve(self, data: bytes, pin_sum: str = None):
        (self.served / NAME).write_bytes(data)
        (self.webview / "cef-pin.txt").write_text(
            f"base https://example.invalid/cef\nversion {VERSION}\n{pin_sum or sha(data)} linux {NAME}\n")

    def run_script(self, *args, extra_env=None, sandbox_check=False):
        env = {k: v for k, v in os.environ.items() if not k.startswith("MS2_SETUP_")}
        env.update({"MS2_SETUP_BASE_URL": self.served.as_uri(), "MS2_SETUP_DATA_DIR": str(self.data)})
        if not sandbox_check:
            env["MS2_SETUP_SKIP_SANDBOX_CHECK"] = "1"
        env.update(extra_env or {})
        return subprocess.run(["bash", str(self.webview / "setup-webview.sh"), *args], env=env,
                              stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, timeout=120)

    def assertInstalled(self):
        self.assertTrue((self.dest / MARKER).is_file())
        self.assertEqual((self.dest / "libcef.so").read_bytes()[:4], b"not ")   # strip fails on the dummy: kept as is
        self.assertEqual((self.dest / "libcef.so").stat().st_mode & 0o777, 0o755)
        for f in ("v8_context_snapshot.bin", "icudtl.dat", "locales/en-US.pak", "LICENSE.txt", "CREDITS.html"):
            self.assertTrue((self.dest / f).is_file(), f)
        for f in ("chrome-sandbox", "cef_app.h", "include", "README.txt", "escape", "x", "Release", "Resources"):
            self.assertFalse(os.path.lexists(self.dest / f), f)
        self.assertEqual([p for p in self.dest.rglob("*") if p.is_symlink()], [])

    # --- arguments
    def test_help_and_unknown_option(self):
        r = self.run_script("--help")
        self.assertEqual(r.returncode, 0)
        self.assertIn("--uninstall", r.stdout)
        self.assertNotIn("set -uo", r.stdout)
        r = self.run_script("--nope")
        self.assertEqual(r.returncode, 2)
        self.assertIn("unknown option --nope", r.stderr)

    # --- install
    def test_install_rerun_uninstall(self):
        r = self.run_script()
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertInstalled()
        self.assertIn("Installed CEF " + VERSION, r.stdout)
        self.assertIn(str(self.data / "logs" / "godot.log"), r.stdout)
        self.assertTrue((self.cef / "dl" / NAME).is_file())
        self.assertFalse((self.cef / "dl" / (NAME + ".part")).exists())
        self.assertFalse((self.cef / f".{VERSION}.new").exists())
        # again: the download is kept and the install replaced
        r = self.run_script()
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("already downloaded", r.stdout)
        self.assertInstalled()
        # the game's page cache, then uninstall: everything goes, cef/ too
        (self.cef / "cache" / "Default").mkdir(parents=True)
        (self.cef / "cache" / "Default" / "Cookies").write_text("c")
        r = self.run_script("--uninstall")
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("Uninstalled", r.stdout)
        self.assertFalse(self.cef.exists())
        self.assertTrue(self.data.is_dir())

    def test_sha_mismatch_installs_nothing(self):
        self.serve(archive(FILES), pin_sum="0" * 64)
        r = self.run_script()
        self.assertEqual(r.returncode, 1)
        self.assertIn("does not match the pinned value", r.stderr)
        self.assertFalse(self.dest.exists())
        self.assertEqual(list((self.cef / "dl").iterdir()), [])

    def test_a_download_that_no_longer_matches_is_fetched_again(self):
        self.assertEqual(self.run_script().returncode, 0)
        (self.cef / "dl" / NAME).write_bytes(b"damaged")
        r = self.run_script()
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertNotIn("already downloaded", r.stdout)
        self.assertInstalled()

    def test_a_missing_download_stops(self):
        (self.served / NAME).unlink()
        r = self.run_script()
        self.assertEqual(r.returncode, 1)
        self.assertIn("download failed", r.stderr)
        self.assertFalse(self.dest.exists())
        self.assertEqual(list((self.cef / "dl").iterdir()), [])

    def test_an_archive_without_libcef_installs_nothing(self):
        files = {k: v for k, v in FILES.items() if k != "Release/libcef.so"}
        self.serve(archive(files))
        r = self.run_script()
        self.assertEqual(r.returncode, 1)
        self.assertIn("has no Release/libcef.so", r.stderr)
        self.assertFalse(self.dest.exists())
        self.assertFalse((self.cef / f".{VERSION}.new").exists())

    def test_an_archive_without_the_run_time_folders_installs_nothing(self):
        self.serve(archive({"README.txt": b"r\n"}))
        r = self.run_script()
        self.assertEqual(r.returncode, 1)
        self.assertIn("cannot unpack", r.stderr)
        self.assertFalse(self.dest.exists())

    def test_a_folder_the_script_did_not_make_is_not_replaced(self):
        self.dest.mkdir(parents=True)
        (self.dest / "mine.txt").write_text("m")
        r = self.run_script()
        self.assertEqual(r.returncode, 1)
        self.assertIn("was not made by this script", r.stderr)
        self.assertEqual(sorted(p.name for p in self.dest.iterdir()), ["mine.txt"])
        self.assertFalse((self.cef / f".{VERSION}.new").exists())

    # --- the sandbox check
    def test_blocked_user_namespaces_stop_before_a_download(self):
        r = self.run_script(extra_env={"MS2_SETUP_NO_USERNS": "1"}, sandbox_check=True)
        self.assertEqual(r.returncode, 1)
        self.assertIn("user namespaces", r.stderr)
        self.assertIn("Nothing was downloaded", r.stderr)
        self.assertFalse(self.cef.exists())

    def test_the_sandbox_check_runs_by_default(self):
        """On this machine: either it passes and installs, or it stops with the user-namespace message and no download."""
        r = self.run_script(sandbox_check=True)
        if r.returncode == 0:
            self.assertInstalled()
        else:
            self.assertIn("user namespaces", r.stderr)
            self.assertFalse(self.cef.exists())

    # --- the pin file
    def test_a_pin_with_a_path_is_refused(self):
        for version, name in (("../x", NAME), (VERSION, "../" + NAME), (VERSION, "a/" + NAME)):
            (self.webview / "cef-pin.txt").write_text(f"base https://e.invalid\nversion {version}\n{'0' * 64} linux {name}\n")
            r = self.run_script()
            self.assertEqual(r.returncode, 1, (version, name))
            self.assertIn("with a path in it", r.stderr)
        self.assertFalse(self.cef.exists())

    def test_a_pin_without_a_linux_line_is_refused(self):
        (self.webview / "cef-pin.txt").write_text(f"base https://e.invalid\nversion {VERSION}\n")
        r = self.run_script()
        self.assertEqual(r.returncode, 1)
        self.assertIn("no base, version or linux archive line", r.stderr)

    def test_no_pin_file_is_refused(self):
        (self.webview / "cef-pin.txt").unlink()
        r = self.run_script()
        self.assertEqual(r.returncode, 1)
        self.assertIn("cef-pin.txt", r.stderr)

    # --- uninstall
    def test_uninstall_without_install_touches_nothing(self):
        r = self.run_script("--uninstall")
        self.assertEqual(r.returncode, 0)
        self.assertIn("Nothing to remove", r.stdout)
        self.assertFalse(self.data.exists())

    def test_uninstall_leaves_a_folder_the_script_did_not_make(self):
        self.assertEqual(self.run_script().returncode, 0)
        (self.cef / "other").mkdir()
        (self.cef / "other" / "keep.txt").write_text("k")
        r = self.run_script("--uninstall")
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertFalse(self.dest.exists())
        self.assertFalse((self.cef / "dl").exists())
        self.assertTrue((self.cef / "other" / "keep.txt").is_file())

    def test_uninstall_removes_a_half_written_install(self):
        half = self.cef / f".{VERSION}.new"
        (half / "x").mkdir(parents=True)
        (half / MARKER).write_text("")
        r = self.run_script("--uninstall")
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertFalse(self.cef.exists())

    def test_uninstall_does_not_need_the_pin(self):
        self.assertEqual(self.run_script().returncode, 0)
        (self.webview / "cef-pin.txt").unlink()
        r = self.run_script("--uninstall")
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertFalse(self.cef.exists())

    # --- the shipped files
    def test_shell_script_syntax(self):
        r = subprocess.run(["bash", "-n", str(WEB / "setup-webview.sh")], stderr=subprocess.PIPE, text=True)
        self.assertEqual(r.returncode, 0, r.stderr)

    def test_the_script_never_installs_or_runs_the_setuid_helper(self):
        text = (WEB / "setup-webview.sh").read_text()
        self.assertNotIn("chmod 4", text)
        self.assertNotIn("u+s", text)
        self.assertNotIn("--no-sandbox", text)
        self.assertNotIn("sudo", text)

    def test_pin_shape(self):
        """The shipped pin: the base the setup downloads from, the version the game reads (WebHost.PinnedVersion), and one
        linux archive with its SHA-256 whose name carries the version."""
        lines = (WEB / "cef-pin.txt").read_text().splitlines()
        fields = [l.split() for l in lines if l.strip() and not l.startswith("#")]
        base = [f[1] for f in fields if f[0] == "base"]
        version = [f[1] for f in fields if f[0] == "version"]
        linux = [f for f in fields if len(f) == 3 and f[1] == "linux"]
        self.assertEqual(len(base), 1)
        self.assertTrue(base[0].startswith("https://"))
        self.assertEqual(len(version), 1)
        self.assertNotIn("/", version[0])
        self.assertEqual(len(linux), 1)
        self.assertRegex(linux[0][0], r"^[0-9a-f]{64}$")
        self.assertEqual(linux[0][2], f"cef_binary_{version[0]}_linux64_minimal.tar.bz2")
        self.assertTrue(re.match(r"^version ", next(l for l in lines if l.startswith("version"))))


if __name__ == "__main__":
    unittest.main()
