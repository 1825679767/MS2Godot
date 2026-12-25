#!/usr/bin/env python3
"""Fails when a release-export game assembly still holds a test hook.

    python3 -I tools/hooks/scan-assembly.py [--repo DIR] [--quiet] MS2Godot.dll

The assembly is the one `dotnet build game/MS2Godot.csproj -c ExportRelease` (or the CI publish) made. It looks, in the
assembly's bytes (type and member names are UTF-8 in the metadata, string literals UTF-16), for
  - every hook name of game/scripts/TestHooks.cs (the environment variables of the Hook class and the command-line options
    of the Flag class), which the release export must not carry (the constants are null there);
  - the name of every top-level class in game/tests (the test scenes' scripts), as a whole name in the metadata, and the
    "Ms2Godot.Tests" namespace;
  - the scripted live runs (MS2_LIVEDRIVE: LiveSession.AutoDrive and CombatRunSteps).
Prints the counts and every hit; exit 0 when there is none, 1 when there is one, 2 on a usage error.
"""
import argparse
import os
import re
import sys


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--repo", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
    ap.add_argument("--quiet", action="store_true", help="print only the hits")
    ap.add_argument("assembly")
    a = ap.parse_args()
    repo = os.path.abspath(a.repo)
    try:
        data = open(a.assembly, "rb").read()
    except OSError as e:
        print(f"scan-assembly: {e}", file=sys.stderr)
        return 2
    hooks_src = open(os.path.join(repo, "game", "scripts", "TestHooks.cs"), encoding="utf-8").read()
    # the hook names: the string values of the Hook constants (the #if MS2_TESTHOOKS list) and the flag names
    names = sorted(set(re.findall(r'public const string \w+ = "([^"]+)";', hooks_src)))
    tests = os.path.join(repo, "game", "tests")
    classes = set()
    for f in sorted(os.listdir(tests)) if os.path.isdir(tests) else []:
        if f.endswith(".cs"):
            classes.update(re.findall(r'(?m)^(?:(?:public|internal|sealed|static|partial|abstract)\s+)*class\s+([A-Za-z_]\w*)',
                                      open(os.path.join(tests, f), encoding="utf-8").read()))
    if not names:
        print("scan-assembly: no hook names found in game/scripts/TestHooks.cs", file=sys.stderr)
        return 2

    def has(s):
        return s.encode("utf-8") in data or s.encode("utf-16-le") in data

    hit_names = [n for n in names if has(n)]
    hit_classes = [c for c in sorted(classes) if b"\0" + c.encode("utf-8") + b"\0" in data]
    ns = b"Ms2Godot.Tests" in data
    hit_runs = [r for r in ("AutoDrive", "CombatRunSteps") if r.encode("utf-8") in data]
    if not a.quiet:
        print(f"hook names: {len(hit_names)} of {len(names)} in the assembly")
        print(f"test classes: {len(hit_classes)} of {len(classes)} in the assembly; Ms2Godot.Tests namespace: {'yes' if ns else 'no'}; "
              f"scripted live runs: {'yes' if hit_runs else 'no'}")
    for n in hit_names:
        print(f"hook name in the assembly: {n}")
    for c in hit_classes:
        print(f"test class in the assembly: {c}")
    if ns:
        print("test namespace in the assembly: Ms2Godot.Tests")
    for r in hit_runs:
        print(f"scripted live run in the assembly: {r}")
    return 1 if hit_names or hit_classes or ns or hit_runs else 0


if __name__ == "__main__":
    sys.exit(main())
