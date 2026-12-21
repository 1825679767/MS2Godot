using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Ms2.UiGen;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The references the UI code compiles against when no assembly has a file (Android: the assemblies sit inside the
/// package): read from the loaded assemblies' metadata, they compile code that uses the framework and Ms2.Avm2 / Ms2.Swf.
/// </summary>
public class InMemoryReferencesTests
{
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
