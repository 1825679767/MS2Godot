using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ms2.UiGen;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The references the UI code compiles against when no assembly has a file (Android: the assemblies sit inside the
/// package): read from the loaded assemblies' metadata, they compile code that uses the framework and Ms2.Avm2 / Ms2.Swf,
/// and the whole UI code of the client (a body file that does not compile is left to the interpreter without an error, so
/// a framework assembly missing from the set would only show as slower dialogs).
/// </summary>
[DataFixture]
public class InMemoryReferencesTests
{
    // one data set's build at a time: each holds the syntax trees of the whole UI code while it compiles
    static readonly object oneBuild = new();

    [Test]
    [GameData]
    public void TheWholeUiCodeCompilesAgainstThem()
    {
        string dll = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"inmem-{Guid.NewGuid():N}.dll");
        try
        {
            string dir = DataSets.Dir();
            UiGenerator.Result r;
            lock (oneBuild) r = UiGenerator.Build(dir, dll, inMemoryReferences: true);
            TestContext.Progress.WriteLine($"in-memory references: body files {r.BodyFiles - r.BadBodyFiles}/{r.BodyFiles}, " +
                                           $"movies {r.MoviesAllCompiled}/{r.MoviesWithCode}, compile {r.CompileSeconds:F1} s");
            Assert.That(r.Errors, Is.Empty);
            Assert.That(r.BodyFiles, Is.GreaterThan(0));
            Assert.That(r.BadBodyFiles, Is.Zero, "a body file left to the interpreter");
            Assert.That(r.MoviesAllCompiled, Is.EqualTo(r.MoviesWithCode));
        }
        finally { File.Delete(dll); }
    }

    [Test]
    public void CompilesAgainstTheLoadedMetadata()
    {
        var refs = UiGenerator.InMemoryReferences();
        const string code = """
            using System.Collections.Generic;
            using System.Linq;
            public static class Probe
            {
                public static int Sum(List<int> xs) => xs.Where(x => x > 0).Sum();
                public static string Gen() => typeof(Ms2.Avm2.Gen).FullName + typeof(Ms2.Swf.Abc.AbcFile).FullName;
            }
            """;
        var comp = CSharpCompilation.Create("Probe", new[] { CSharpSyntaxTree.ParseText(code) }, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var ms = new MemoryStream();
        var emit = comp.Emit(ms);
        Assert.That(emit.Success, Is.True, string.Join("\n", emit.Diagnostics));
    }
}
