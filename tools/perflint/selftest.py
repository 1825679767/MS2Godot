#!/usr/bin/env python3
"""Self-test of perf-lint.py in a throwaway git repo: python3 -I tools/perflint/selftest.py (exit 0 = all pass)."""
import os, subprocess, sys, tempfile
LINT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "perf-lint.py")
G = ["git", "-c", "user.name=t", "-c", "user.email=t@t"]
def run(cwd, *a): return subprocess.run(a, cwd=cwd, capture_output=True, text=True)
def lint(cwd, *a): r = run(cwd, sys.executable, "-I", LINT, *a); return r.returncode, r.stdout + r.stderr

BASE = '''using Godot;
public partial class T : Node
{
    static string Get(string a, string b) => a;
    static string Cfg => Get("MS2_DATA", "data");
    public override void _Process(double d)
    {
        Cold();
    }
    void Cold()
    {
    }
    void Setup()
    {
    }
}
'''
def check(name, ok):
    print(("ok   " if ok else "FAIL ") + name); return ok

def main():
    d = tempfile.mkdtemp(prefix="perflint-selftest-")
    run(d, "git", "init", "-q", "-b", "main"); os.makedirs(d + "/game/scripts")
    p = d + "/game/scripts/T.cs"; open(p, "w").write(BASE)
    run(d, *G, "add", "."); run(d, *G, "commit", "-qm", "base")
    run(d, "git", "branch", "base"); run(d, "git", "checkout", "-qb", "work")
    res = []
    # a pure rename (also to a path with a space) has no added lines
    run(d, "git", "mv", "game/scripts/T.cs", "game/scripts/T t.cs"); run(d, *G, "commit", "-qm", "mv")
    rc, out = lint(d, "base"); res.append(check("pure rename to a path with a space: clean", rc == 0 and "clean" in out))
    p = d + "/game/scripts/T t.cs"; s = open(p).read()
    s = s.replace("        Cold();\n", '        Cold();\n        var a = GetNode("A");\n        var h = space.IntersectRay(q);\n        var arr = new Godot.Collections.Array();\n')
    s = s.replace("    void Cold()\n    {\n", '    void Cold()\n    {\n        var k = GetChildren();\n')
    s = s.replace("    void Setup()\n    {\n", '    void Setup()\n    {\n        var b = GetNode("B");\n        using var r = (Godot.Collections.Array)space.IntersectShape(q, 1);\n        var c = Get("x", "y");\n')
    open(p, "w").write(s); run(d, *G, "commit", "-qam", "edit")
    rc, out = lint(d, "base")
    if os.environ.get("SELFTEST_VERBOSE"): print(out)
    res.append(check("rename + edit: per-frame literal name fails", rc == 1 and 'T t.cs:9: string literal' in out))
    res.append(check("callee of _Process: GetChildren fails", "T t.cs:15: GetChildren" in out))
    res.append(check("undisposed IntersectRay fails", "T t.cs:10: physics query" in out))
    res.append(check("per-call new Array fails", "T t.cs:11: new Godot Array" in out))
    res.append(check("cold method: note, not a hit", "note: game/scripts/T t.cs:19: string literal" in out))
    res.append(check("using var cast IntersectShape passes", "T t.cs:20" not in out))
    res.append(check("bare Get next to a C# Get helper is not Godot", ":20:" not in out and "T t.cs:5" not in out))
    open(d + "/game/scripts/U.cs", "w").write('using Godot;\nusing Godot.Collections;\npublic partial class U : Node\n{\n    public override void _Process(double d)\n    {\n        foreach (Dictionary g in ts.Glyphs())\n        {\n            var a = (float)g["advance"];\n            var b = (float)g[Keys.Advance];\n            var c = ((Godot.Collections.Dictionary)o)["k"];\n        }\n        var hit = space.IntersectRay(q);\n        var r = hit["position"];\n        var sys = new System.Collections.Generic.Dictionary<string, int>();\n        var s = sys["x"];\n        foreach (var p in obj.GetPropertyList()) { var n = p["name"]; }\n    }\n}\n')
    run(d, *G, "add", "."); run(d, *G, "commit", "-qm", "u")
    rc, out = lint(d, "base")
    res.append(check("string literal key on a Godot Dictionary fails, a static key passes", "U.cs:9: string literal key" in out and "U.cs:10" not in out and "U.cs:11: string literal key" in out and "U.cs:14: string literal key" in out and "U.cs:16" not in out and "U.cs:17: string literal key" in out))
    open(d + "/game/scripts/V.cs", "w").write('using Godot;\npublic partial class V : Node\n{\n    bool Read(Texture2D tex)\n    {\n        var img = tex.GetImage();\n        if (img.IsEmpty()) return false;\n        img.Dispose();\n        return true;\n    }\n    bool Kept(Texture2D tex)\n    {\n        using var img = tex.GetImage();\n        if (img.IsEmpty()) return false;\n        return true;\n    }\n    void Once(Texture2D tex)\n    {\n        var img = tex.GetImage();\n        img.Dispose();\n    }\n}\n')
    run(d, *G, "add", "."); run(d, *G, "commit", "-qm", "v")
    rc, out = lint(d, "base")
    res.append(check("GetImage disposed by hand after a return fails, using var and no return pass", "V.cs:6: GetImage()" in out and "V.cs:13" not in out and "V.cs:19" not in out))
    os.makedirs(d + "/tests/Shared"); os.makedirs(d + "/tests/Ms2.X.Tests")
    open(d + "/tests/Shared/Alloc.cs", "w").write("static class Alloc { static long R() => GC.GetAllocatedBytesForCurrentThread(); }\n")
    old = "class Old { void T() { long b = GC.GetAllocatedBytesForCurrentThread(); } }\n"
    open(d + "/tests/Ms2.X.Tests/Old.cs", "w").write(old)
    run(d, *G, "add", "."); run(d, *G, "commit", "-qm", "old test"); run(d, "git", "branch", "-f", "tbase")
    T = ('class A\n{\n    void Bare()\n    {\n        long b = GC.GetAllocatedBytesForCurrentThread();\n        F();\n    }\n'
         '    void Good()\n    {\n        long x = Alloc.Least(() =>\n        {\n            long b = GC.GetAllocatedBytesForCurrentThread();\n            F();\n        });\n    }\n'
         '    void Named()\n    {\n        long Window()\n        {\n            long b = GC.GetAllocatedBytesForCurrentThread();\n            return b;\n        }\n        Assert.That(Alloc.Least(Window), Is.Zero);\n    }\n'
         '    void Own()\n    {\n        // alloc-window: one call, a size limit\n        long a = 1;\n        long b = GC.GetAllocatedBytesForCurrentThread();\n    }\n'
         '    void NoReason()\n    {\n        // alloc-window:\n        long b = GC.GetAllocatedBytesForCurrentThread();\n    }\n}\n')
    open(d + "/tests/Ms2.X.Tests/A.cs", "w").write(T)
    open(d + "/tests/Ms2.X.Tests/Old.cs", "w").write(old + "// touched\n")
    run(d, *G, "add", "."); run(d, *G, "commit", "-qm", "tests")
    rc, out = lint(d, "tbase")
    if os.environ.get("SELFTEST_VERBOSE"): print(rc, out)
    res.append(check("test read: bare window and an empty reason fail; Alloc.Least, a named window and a reason pass; old lines and Alloc.cs are not read",
                     rc == 1 and "A.cs:5:" in out and "A.cs:34:" in out and out.count("GetAllocatedBytes") == 2 and "A.cs:12" not in out and "A.cs:20" not in out and "A.cs:28" not in out and "Old.cs" not in out))
    res.append(check("flags: unknown rc 2, --head without value rc 2", lint(d, "--bogus")[0] == 2 and lint(d, "--head")[0] == 2))
    res.append(check("bad ref rc 2", lint(d, "nonexistent-ref")[0] == 2))
    os.makedirs(d + "/game/sub"); res.append(check("--all from a subdirectory", subprocess.run([sys.executable, "-I", LINT, "--all"], cwd=d + "/game/sub", capture_output=True, text=True).returncode == 0))
    return 0 if all(res) else 1
sys.exit(main())
