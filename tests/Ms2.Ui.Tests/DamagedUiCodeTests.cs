using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ms2.Avm2;
using Ms2.Formats.Cache;
using Ms2.UiGen;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A damaged or unloadable file of the built UI code (<see cref="UiCodeFile"/>): it is seen before it is loaded, the caller
/// gets no exception and goes on with the interpreter, and the next setup step builds it again. The assemblies here are
/// small ones made by the test, with the registration the generated ones have.
/// </summary>
[NonParallelizable]   // the table of loaded bodies is the process's
public class DamagedUiCodeTests
{
    string dir;
    readonly List<string> warnings = new();

    [SetUp]
    public void SetUp()
    {
        dir = Path.Combine(Path.GetTempPath(), "ms2-uicode-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        warnings.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        // a loaded assembly's file stays held on Windows
        try { Directory.Delete(dir, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    const string TwoBlocks = "public static class Ms2UiGen { public static void Init() { R0(); R1(); } "
        + "static void R0() => Ms2.Avm2.GeneratedCode.Register(\"HASH-0\", new Ms2.Avm2.CompiledBody[1]); "
        + "static void R1() { FAIL Ms2.Avm2.GeneratedCode.Register(\"HASH-1\", new Ms2.Avm2.CompiledBody[1]); } }";

    /// <summary>An assembly of its own name in the folder, HASH replaced by that name; the hashes it registers start with it.</summary>
    string Assembly(string source, out string name, string fail = "")
    {
        name = "UiCodeTest" + Guid.NewGuid().ToString("N");
        var path = Path.Combine(dir, name + ".dll");
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
            .Append(typeof(GeneratedCode).Assembly.Location).Distinct().Select(p => MetadataReference.CreateFromFile(p));
        var made = CSharpCompilation.Create(name, new[] { CSharpSyntaxTree.ParseText(source.Replace("HASH", name).Replace("FAIL", fail)) }, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(path + ".tmp");
        Assert.That(made.Success, Is.True, string.Join("\n", made.Diagnostics));
        return path;
    }

    string Published(string source, out string name, string fail = "")
    {
        var path = Assembly(source, out name, fail);
        FileSum.Publish(path + ".tmp", path);
        return path;
    }

    int Load(string dll, out string from, string image = null, string build = "game-1") =>
        UiCodeFile.Load(dll, _ => image, build, warnings.Add, out from);

    [Test]
    public void ARegistrationThatFailsPartWayLeavesNoBlockBehind()
    {
        var dll = Assembly(TwoBlocks, out var name, "if (System.DateTime.Now.Ticks > 0) throw new System.InvalidOperationException(\"part way\");");
        File.Move(dll + ".tmp", dll);
        int before = GeneratedCode.Count;
        Assert.Catch(() => GeneratedCode.LoadAssembly(dll));
        Assert.That(GeneratedCode.Find(name + "-0"), Is.Null, "the block registered before the failure");
        Assert.That(GeneratedCode.Count, Is.EqualTo(before));
    }

    [Test]
    public void AnAssemblyWithNoRegistrationIsNoUiCode()
    {
        var dll = Assembly("public static class Other { }", out _);
        File.Move(dll + ".tmp", dll);
        Assert.Throws<BadImageFormatException>(() => GeneratedCode.LoadAssembly(dll));
    }

    [Test]
    public void AWholeFileIsLoaded()
    {
        var dll = Published(TwoBlocks, out var name);
        Assert.That(UiCodeFile.Whole(dll), Is.True);
        try
        {
            Assert.That(Load(dll, out var from), Is.EqualTo(2));
            Assert.That(from, Is.EqualTo(dll));
            Assert.That(warnings, Is.Empty);
            Assert.That(GeneratedCode.Find(name + "-1"), Is.Not.Null);
        }
        finally { GeneratedCode.Remove(name + "-0"); GeneratedCode.Remove(name + "-1"); }
    }

    /// <summary>One byte changed anywhere, the end cut off, all of it zeros, nothing left: seen, not loaded, built again.</summary>
    [Test]
    public void ADamagedFileIsNotLoaded()
    {
        var dll = Published(TwoBlocks, out var name);
        var good = File.ReadAllBytes(dll);
        var cases = new List<(string what, byte[] bytes)>
        {
            ("cut off", good[..(good.Length / 2)]), ("zeros", new byte[good.Length]), ("empty", Array.Empty<byte>()), ("longer", good.Append((byte)0).ToArray()),
        };
        for (int at = 0; at < good.Length; at += 97)
        {
            var b = (byte[])good.Clone();
            b[at] ^= 0x10;
            cases.Add(($"byte {at}", b));
        }
        foreach (var (what, bytes) in cases)
        {
            File.WriteAllBytes(dll, bytes);
            warnings.Clear();
            Assert.That(UiCodeFile.Whole(dll), Is.False, what);
            Assert.That(Load(dll, out var from), Is.EqualTo(0), what);
            Assert.That(from, Is.Null, what);
            Assert.That(warnings, Has.Count.EqualTo(1), what);
            Assert.That(GeneratedCode.Find(name + "-0"), Is.Null, what);
        }
    }

    /// <summary>A file of an earlier version has no sum: the setup step builds it again; where it could not, a good one still
    /// loads and a bad one is no exception.</summary>
    [Test]
    public void AFileWithNoSumIsBuiltAgainAndStillLoads()
    {
        var bad = Path.Combine(dir, "Bad.dll");
        File.WriteAllBytes(bad, new byte[4096]);
        Assert.That(UiCodeFile.Whole(bad), Is.False);
        Assert.That(Load(bad, out var from), Is.EqualTo(0));
        Assert.That(from, Is.Null);
        Assert.That(warnings, Has.Count.EqualTo(1));

        var dll = Published(TwoBlocks, out var name);
        FileSum.Drop(dll);
        Assert.That(UiCodeFile.Whole(dll), Is.False);
        try { Assert.That(Load(dll, out from), Is.EqualTo(2)); }
        finally { GeneratedCode.Remove(name + "-0"); GeneratedCode.Remove(name + "-1"); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ADamagedImageLeavesTheAssembly(bool withSum)
    {
        var dll = Published(TwoBlocks, out var name);
        var image = Path.Combine(dir, "image.dll");
        File.Copy(dll, image + ".tmp");
        FileSum.Publish(image + ".tmp", image);
        File.WriteAllBytes(image, new byte[4096]);
        if (!withSum) FileSum.Drop(image);
        try
        {
            Assert.That(Load(dll, out var from, image), Is.EqualTo(2));
            Assert.That(from, Is.EqualTo(dll));
            Assert.That(warnings, Has.Count.EqualTo(1));
            Assert.That(UiCodeFile.Whole(dll), Is.True, "the assembly is not built again for its image");
        }
        finally { GeneratedCode.Remove(name + "-0"); GeneratedCode.Remove(name + "-1"); }
    }

    /// <summary>Code that is whole and does not load (made against another build of the libraries) is built again at the next
    /// launch, and once only for one build of the game.</summary>
    [Test]
    public void CodeThatDoesNotLoadIsBuiltAgainOnce()
    {
        const string source = "public static class Other { }";
        var dll = Published(source, out _);
        Assert.That(Load(dll, out _), Is.EqualTo(0));
        Assert.That(UiCodeFile.Whole(dll), Is.False, "the next setup step builds it again");
        void Rebuilt() { File.Copy(dll, dll + ".tmp", true); FileSum.Publish(dll + ".tmp", dll); }
        Rebuilt();
        Assert.That(Load(dll, out _), Is.EqualTo(0));
        Assert.That(UiCodeFile.Whole(dll), Is.True, "it failed again: no build at every launch");
        Assert.That(Load(dll, out _, build: "game-2"), Is.EqualTo(0));
        Assert.That(UiCodeFile.Whole(dll), Is.False, "another build of the game tries again");
        Assert.That(warnings, Has.Count.EqualTo(3));
    }

    /// <summary>Every window that needs the UI code asks <c>UiCode.Load</c> with no catch of its own, so that one never throws:
    /// all it does before the log line is in <see cref="UiCodeFile.Load"/> or under its own catch.</summary>
    [Test]
    public void TheGamesLoadGoesThroughTheCheckedOne()
    {
        var src = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "game", "scripts", "UiCode.cs"));
        int at = src.IndexOf("public static bool Load(string dataDir)", StringComparison.Ordinal);
        Assert.That(at, Is.GreaterThan(0));
        var body = src[at..src.IndexOf("return loaded = true;", at, StringComparison.Ordinal)];
        Assert.That(body, Does.Contain("UiCodeFile.Load(dll"));
        Assert.That(body, Does.Contain("try { dll = DllPath(dataDir); }"), "the client file's hash is read under a catch");
        Assert.That(src, Does.Not.Contain("GeneratedCode.LoadAssembly("));
        Assert.That(src, Does.Contain("Built(string dataDir) => UiCodeFile.Whole("), "the setup step builds what is not whole");
    }

    static string Here([CallerFilePath] string f = null) => f;
}
