#!/usr/bin/env python3
"""Turns the addresses of a crash into function names.

  engine/crash-names.py <last-crash.log or crash-<pid>.txt> <symbol file or folder>...

The first file holds stack lines of the form "#3  0x00005603b2f95f85 n/a (MS2Godot.x86_64 + 0x3395f85)": the engine's
crash record (engine patch 0051) or systemd's. The others are the engine release's *.debugsymbols files, a folder with them, or
any program or library with symbols. A file is used for the module with the same build id; a log that gives no build id
(systemd's lines) takes the only symbol file given for the game's own program. Needs llvm-symbolizer or addr2line.
"""
import mmap
import re
import shutil
import struct
import subprocess
import sys
from pathlib import Path

LINE = re.compile(r"^(\s*(?:\d{4}-\S+ \S+ )?)(#\d+|\+0x[0-9a-f]+)( +0x[0-9a-f]+ )(\S+) \((\S+) \+ 0x([0-9a-f]+)\)\s*$")
MODULE = re.compile(r"^\s+(\S+) 0x[0-9a-f]+ ([0-9a-f]{16,})?(?: ?([0-9a-f]{8})-[0-9a-f]+)?\s*$")
LIBRARY = re.compile(r"\.so(\.|$)|\.dll$|^\[", re.IGNORECASE)


def elf_build_id(data):
    """The GNU build id, from the note sections (a symbol file keeps them)."""
    shoff, = struct.unpack_from("<Q", data, 0x28)
    size, count = struct.unpack_from("<HH", data, 0x3A)
    for i in range(count):
        kind, _, _, offset, length = struct.unpack_from("<IQQQQ", data, shoff + i * size + 4)
        if kind != 7:  # SHT_NOTE
            continue
        at, end = offset, offset + length
        while at + 12 <= end:
            name, desc, note = struct.unpack_from("<III", data, at)
            body = at + 12 + (name + 3 & ~3)
            if note == 3 and data[at + 12:at + 15] == b"GNU":
                return bytes(data[body:body + desc]).hex()
            at = body + (desc + 3 & ~3)
    return None


def pe_info(data):
    """The id of the symbol file (RSDS), the link time, and the image base the symbols' addresses count from. A Windows
    symbol file has lost the first (its section is empty there), so the link time names it."""
    pe, = struct.unpack_from("<I", data, 0x3C)
    sections, linked = struct.unpack_from("<HI", data, pe + 6)
    linked = f"{linked:08x}"
    optional, = struct.unpack_from("<H", data, pe + 20)
    base, = struct.unpack_from("<Q", data, pe + 24 + 24)
    debug, debug_size = struct.unpack_from("<II", data, pe + 24 + 112 + 6 * 8)
    for i in range(sections):
        virtual_size, virtual, raw_size, raw = struct.unpack_from("<IIII", data, pe + 24 + optional + i * 40 + 8)
        if not (raw and virtual <= debug < virtual + min(virtual_size, raw_size)):
            continue
        for at in range(raw + debug - virtual, raw + debug - virtual + debug_size, 28):
            kind, _, address, _ = struct.unpack_from("<IIII", data, at + 12)
            view = raw + address - virtual
            if kind == 2 and data[view:view + 4] == b"RSDS":
                return bytes(data[view + 4:view + 20]).hex(), linked, base
    return None, linked, base


class Symbols:
    def __init__(self, path):
        self.path, self.base, self.id, self.linked = path, 0, None, None
        with open(path, "rb") as f, mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ) as data:
            if data[:5] == b"\x7fELF\x02":
                self.id = elf_build_id(data)
            elif data[:2] == b"MZ":
                self.id, self.linked, self.base = pe_info(data)
            else:
                raise ValueError("neither a 64-bit ELF nor a PE file")

    def is_of(self, build, linked):
        """By the id where both sides have one: a link time can be 0 or the same for two builds."""
        if self.id and build:
            return self.id == build
        return bool(linked) and linked.strip("0") != "" and self.linked == linked

    def names(self, addresses):
        """{address: "function (file:line) < inlined into ..."}"""
        text = "".join(f"0x{a + self.base:x}\n" for a in addresses)
        tool = shutil.which("llvm-symbolizer")
        if tool:
            command = [tool, "--output-style=GNU", "--functions", "--inlines", "--demangle", "--addresses", "-e", self.path]
        else:
            command = ["addr2line", "-afiC", "-e", self.path]
        try:
            out = subprocess.run(command, input=text, capture_output=True, text=True, check=True).stdout.splitlines()
        except FileNotFoundError:
            sys.exit("llvm-symbolizer or addr2line is needed (LLVM, binutils)")
        except subprocess.CalledProcessError as e:
            print(f"{self.path}: {e.stderr.strip() or e}", file=sys.stderr)
            return {}
        found, current = {}, None
        rows = iter(out)
        for row in rows:
            if re.fullmatch(r"0x[0-9a-f]+", row):
                current = found.setdefault(int(row, 16) - self.base, [])
            elif current is not None and row:
                where = next(rows, "").split(" (discriminator")[0]
                current.append(row if where.startswith("??") else f"{row} ({short(where)})")
        return {a: " < ".join(n) for a, n in found.items() if n and not n[0].startswith("??")}


def short(where):
    """The path inside the Godot source, without the build machine's folders."""
    path = where.replace("/./", "/")
    return path.split("/godot/", 1)[1] if "/godot/" in path else path.rsplit("/", 1)[-1] if path.startswith("/") else path


def main():
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    try:
        lines = Path(sys.argv[1]).read_text(encoding="utf-8", errors="replace").splitlines()
    except OSError as e:
        sys.exit(f"{sys.argv[1]}: {e.strerror}")
    files = []
    for arg in map(Path, sys.argv[2:]):
        found = sorted(p for p in arg.iterdir() if p.suffix == ".debugsymbols") if arg.is_dir() else [arg]
        files += found
        if not found:
            print(f"{arg}: no .debugsymbols file in it", file=sys.stderr)
    symbols = []
    for path in files:
        try:
            symbols.append(Symbols(str(path)))
        except (OSError, ValueError, OverflowError, struct.error) as e:
            print(f"{path}: {e}", file=sys.stderr)

    ids = {m[1]: (m[2], m[3]) for m in map(MODULE.match, lines) if m}
    wanted = {}  # module: addresses
    for m in filter(None, map(LINE.match, lines)):
        # an address after a call belongs to the call before it
        wanted.setdefault(m[5], set()).add(int(m[6], 16) - (m[2] != "#0"))
    names = {}
    for module, addresses in wanted.items():
        build, linked = ids.get(module, (None, None))
        match = next((s for s in symbols if s.is_of(build, linked)), None)
        if match is None and not ids and not LIBRARY.search(module) and len(symbols) == 1:
            match = symbols[0]
            print(f"{module}: the log gives no build id; {match.path} is taken as its symbol file", file=sys.stderr)
        if match is None:
            if not LIBRARY.search(module):
                print(f"{module}: no symbol file with build id {build or '(not in the log)'}", file=sys.stderr)
            continue
        names[module] = match.names(sorted(addresses))
    if not wanted:
        print(f"{sys.argv[1]}: no stack line in it", file=sys.stderr)
    for line in lines:
        m = LINE.match(line)
        name = m and names.get(m[5], {}).get(int(m[6], 16) - (m[2] != "#0"))
        print(f"{m[1]}{m[2]}{m[3]}{name}" if name else line)


if __name__ == "__main__":
    main()
