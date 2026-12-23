#!/usr/bin/env python3
"""Tests of engine/crash-names.py with files it cannot use, and with a symbol file of another build: python3 -I engine/test_crash_names.py

Standard library only, so CI runs it on the plain runner; the cases that name a function need a C compiler and addr2line."""
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import unittest

TOOL = os.path.join(os.path.dirname(os.path.abspath(__file__)), "crash-names.py")
IDS = "Modules named above (first address, build id):\n   game{} 0x0000000000000000 {}\nEnd of the record\n"


def pe(linked, base=0x140000000):
    """The headers of a 64-bit Windows file with this link time and no symbol file id."""
    data = bytearray(1024)
    data[:2] = b"MZ"
    struct.pack_into("<I", data, 0x3C, 0x80)
    data[0x80:0x84] = b"PE\0\0"
    struct.pack_into("<HHI", data, 0x84, 0x8664, 0, linked)
    struct.pack_into("<HHQ", data, 0x80 + 20, 240, 0, 0)
    struct.pack_into("<Q", data, 0x80 + 24 + 24, base)
    return bytes(data)


class CrashNames(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir)

    def file(self, name, data):
        path = os.path.join(self.dir, name)
        with open(path, "wb") as f:
            f.write(data if isinstance(data, bytes) else data.encode())
        return path

    def run_tool(self, *args, **env):
        p = subprocess.run([sys.executable, "-I", TOOL, *args], capture_output=True, text=True, env={**os.environ, **env})
        self.assertNotIn("Traceback", p.stderr)
        return p

    def log(self, frames="   #0  0x0000000000001000 n/a (game + 0x1000)\n", ids=""):
        return self.file("log.txt", "Crash record 1\nStack trace of the thread:\n" + frames + ids)

    def test_a_file_that_is_no_symbol_file_leaves_the_log_as_it_is(self):
        log = self.log(ids=IDS.format("", "0123456789abcdef0123"))
        for name, data in (("empty", b""), ("text", b"hello, no symbols here"), ("mz", b"MZ"), ("elf", b"\x7fELF"),
                           ("elf32", b"\x7fELF\x01" + bytes(100)), ("cut", b"\x7fELF\x02" + b"\xff" * 100), ("cut_pe", pe(1)[:200])):
            with self.subTest(name):
                p = self.run_tool(log, self.file(name, data))
                self.assertEqual(p.returncode, 0, p.stderr)
                self.assertIn("(game + 0x1000)", p.stdout)
                self.assertIn(name + ":", p.stderr)

    def test_a_log_that_is_missing_or_has_no_stack_says_so(self):
        self.assertEqual(self.run_tool(os.path.join(self.dir, "none.txt"), TOOL).returncode, 1)
        self.assertEqual(self.run_tool(self.dir, TOOL).returncode, 1)
        self.assertIn("no stack line", self.run_tool(self.file("other.txt", "a log\n"), TOOL).stderr)
        self.assertIn("no .debugsymbols file", self.run_tool(self.log(), self.dir).stderr)

    def test_a_windows_file_of_another_build_is_not_taken(self):
        own = "0123456789abcdef0123456789abcdef"
        for linked, ids, taken in ((0x6B2B5486, "6b2b5486-a2000", True), (0x6B2B5487, "6b2b5486-a2000", False), (0, "00000000-a2000", False)):
            with self.subTest(ids=ids, linked=linked):
                p = self.run_tool(self.log("   #0  0x0000000000001000 n/a (game.exe + 0x1000)\n", IDS.format(".exe", f"{own} {ids}")), self.file("game.debugsymbols", pe(linked)))
                self.assertEqual("no symbol file" not in p.stderr, taken, p.stderr)

    @unittest.skipUnless(shutil.which("cc") and shutil.which("addr2line"), "no C compiler")
    def test_the_file_with_the_same_build_id_gives_the_names(self):
        source = self.file("a.c", "int number(int a) { return a + 1; }\nint main(void) { return number(1); }\n")
        program = os.path.join(self.dir, "game")
        subprocess.run(["cc", "-g", "-O0", "-Wl,--build-id", source, "-o", program], check=True)
        build = re.search(r"Build ID: (\w+)", subprocess.run(["readelf", "-n", program], capture_output=True, text=True, check=True).stdout)[1]
        at = next(int(line.split()[0], 16) for line in subprocess.run(["nm", program], capture_output=True, text=True, check=True).stdout.splitlines() if line.endswith(" number"))
        frame = f"   #0  0x0000000000001000 n/a (game + 0x{at:x})\n"
        self.assertRegex(self.run_tool(self.log(frame, IDS.format("", build)), program).stdout, r"#0 .* number \(.*a\.c:1\)")
        self.assertNotIn(" number", self.run_tool(self.log(frame, IDS.format("", "0" * 40)), program).stdout)
        no_tool = self.run_tool(self.log(frame, IDS.format("", build)), program, PATH=self.dir)
        self.assertEqual(no_tool.returncode, 1)
        self.assertIn("is needed", no_tool.stderr)


if __name__ == "__main__":
    unittest.main()
