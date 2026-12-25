#!/usr/bin/env python3
"""Self-test of parallel-lint.py on a throwaway tree: python3 -I tools/parallellint/selftest.py (exit 0 = all pass)."""
import os, shutil, subprocess, sys, tempfile
LINT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "parallel-lint.py")

def put(root, rel, text):
    p = os.path.join(root, rel); os.makedirs(os.path.dirname(p), exist_ok=True)
    with open(p, "w") as f: f.write(text)

def lint(root, *a):
    r = subprocess.run([sys.executable, "-I", LINT, "--root", root, *a], capture_output=True, text=True)
    return r.returncode, r.stdout + r.stderr

def check(name, ok):
    print(("ok   " if ok else "FAIL ") + name); return ok

SRC = '''using System;
using System.Threading;
namespace Prod;
public static class Hooks
{
    public static Action<string> Sound;
    public static Func<int, int> Clock = _ => 0;
    public static int Mode { get; set; }
    public static int ReadOnlyMode { get; private set; }
    public static event Action Left;
    public static readonly object Gate = new();
    public static long A, B;
    [ThreadStatic] public static Action<string> PerThread;
    static readonly AsyncLocal<object> scoped = new();
    public static object Scoped { get => scoped.Value; set => scoped.Value = value; }
    static int zone;
    public static void SetZone(int z) { zone = z; }
    public static void Pure(int z) { var q = z; }
}
'''
ASM = '[assembly: NUnit.Framework.Parallelizable(NUnit.Framework.ParallelScope.Fixtures)]\n'
FIX = '''using System;
using NUnit.Framework;
using Prod;

[TestFixture]
public class RacyTests
{
    [Test] public void Field() { Hooks.Sound = s => { }; }               // HIT
    [Test] public void Prop() { Hooks.Mode = 3; }                          // HIT
    [Test] public void Event() { Hooks.Left += () => { }; }                // HIT
    [Test] public void Lambda() { Hooks.Clock = n => n + 1; }              // HIT
    [Test] public void Multi() { Hooks.B = 4; }                            // HIT
    [Test] public void Env() { Environment.SetEnvironmentVariable("X", "1"); }   // HIT
    [Test] public void Method() { Hooks.SetZone(1); Hooks.Pure(1); }       // HIT: SetZone assigns a static of its type, Pure does not
    [Test] public void PerThread() { Hooks.PerThread = null; }             // thread-static: fine
    [Test] public void Scoped() { Hooks.Scoped = new object(); }           // async-local backed: fine
    [Test] public void Private() { Hooks.ReadOnlyMode = 1; }               // not settable from outside (would not compile): ignored
    [Test] public void Same() { Hooks.Sound = null; Hooks.Gate.ToString(); var x = Hooks.Mode == 3; }   // HIT: Sound is, == is not
    [Test] public void Escaped()
    {
        // parallel-ok: the hook is only read by this fixture's own movie
        Hooks.Sound = null;
        Hooks.Mode = 1; // parallel-ok: restored under the lock
    }
}

[TestFixture, NonParallelizable]
public class SerialTests
{
    [OneTimeSetUp] public void Up() { Hooks.Sound = null; }               // HIT: runs outside the exclusive lock
    [Test] public void T() { Hooks.Sound = s => { }; Hooks.Left += null; }
}

[NonParallelizable]
public class SerialBase { }
public class DerivedTests : SerialBase
{
    [Test] public void T() { Hooks.Mode = 7; }
}

[NonParallelizable]
public class HeldTests
{
    [OneTimeSetUp] public void Up() { ExclusiveFixturesAttribute.Hold(); Hooks.Sound = null; }
    [OneTimeTearDown] public void Down() { Hooks.Sound = null; ExclusiveFixturesAttribute.Unhold(); }
}

public class MethodLevelTests
{
    [Test, NonParallelizable] public void Alone() { Hooks.Mode = 1; }
    [Test] public void Beside() { Hooks.Mode = 2; }                        // HIT
}

[SetUpFixture]
public class AllSetUp
{
    [OneTimeSetUp] public void Up() { Hooks.Clock = null; }
}

public class OwnTypeTests
{
    sealed class Hooks { public static int Mode; }
    [Test] public void T() { Hooks.Mode = 1; }                            // the file's own nested type of the same name: not the product's
    class Rig { public int Mode; }
    [Test] public void U() { var r = new Rig(); r.Mode = 1; var hooks = new Prod.Hooks(); }
}
'''

def line_of(fix, needle):
    return [i for i, l in enumerate(fix.split("\n"), 1) if needle in l]

def main():
    root = tempfile.mkdtemp(prefix="parallellint-selftest-"); res = []
    try:
        put(root, "src/Prod/Hooks.cs", SRC)
        put(root, "tests/Par.Tests/AssemblyParallel.cs", "using NUnit.Framework;\n" + ASM)
        put(root, "tests/Par.Tests/Fixtures.cs", FIX)
        put(root, "tests/Seq.Tests/Fixtures.cs", FIX)          # no assembly attribute: not checked
        rc, out = lint(root)
        if os.environ.get("SELFTEST_VERBOSE"): print(out)
        got = {int(l.split(":")[1]) for l in out.splitlines() if l.startswith("tests/Par.Tests/Fixtures.cs:")}
        want = set(line_of(FIX, "// HIT"))
        res.append(check("rc 1 on racy fixtures", rc == 1))
        res.append(check("a static field, property, event, lambda hook, second declarator, env var, one-time set-up and a method beside a [NonParallelizable] one are hits, and nothing else is: got %s want %s" % (sorted(got), sorted(want)), got == want))
        res.append(check("the one-time set-up message names the lock", "outside the exclusive lock" in out))
        res.append(check("--census lists every assignment, rc 0", lint(root, "--census")[0] == 0 and "safe" in lint(root, "--census")[1] and "racy" in lint(root, "--census")[1] and "escaped" in lint(root, "--census")[1]))
        res.append(check("an assembly without parallel fixtures is not checked", "Seq.Tests" not in out))
        put(root, "tests/Par.Tests/Fixtures.cs", "using NUnit.Framework;\nusing Prod;\n[NonParallelizable]\npublic class A { [Test] public void T() { Hooks.Sound = null; } }\npublic class B { [Test] public void T() { var x = Hooks.Mode; } }\n")
        rc, out = lint(root); res.append(check("a clean tree: rc 0", rc == 0 and "clean" in out))
        put(root, "tests/Par.Tests/Parts.cs", "using NUnit.Framework;\nusing Prod;\npublic partial class A { [Test] public void U() { Hooks.Sound = null; } }\n")
        put(root, "tests/Par.Tests/Fixtures.cs", "using NUnit.Framework;\nusing Prod;\n[NonParallelizable]\npublic partial class A { [Test] public void T() { Hooks.Sound = null; } }\n")
        rc, out = lint(root); res.append(check("[NonParallelizable] on one part of a partial class holds for its other files", rc == 0))
        put(root, "tests/Par.Tests/Fixtures.cs", "using NUnit.Framework;\nusing Prod;\npublic partial class A { [Test] public void T() { var x = Hooks.Mode; } }\n")
        rc, out = lint(root); res.append(check("a partial class without it on any part is a hit", rc == 1 and "Parts.cs:3" in out))
        res.append(check("bad flag rc 2, no tests directory rc 2", lint(root, "--bogus")[0] == 2 and lint(os.path.join(root, "src"))[0] == 2))
    finally:
        shutil.rmtree(root, ignore_errors=True)
    return 0 if all(res) else 1

if __name__ == "__main__": sys.exit(main())
