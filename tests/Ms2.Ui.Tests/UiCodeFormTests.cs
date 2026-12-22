using System.Reflection;
using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Formats.Tests;
using AbcFile = Ms2.Swf.Abc.AbcFile;
using Ms2.UiGen;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The generated UI code (Ms2.UiCode.dll) is built once per install and kept: its key is the hash of Gfx.m2d and
/// <see cref="UiGenerator.Version"/>, not the game build. An edit that changes the generated code, or a member of the runtime
/// that the kept code calls, reaches an install that has the old file only with a new version. Without one the old code
/// keeps running, or fails with a MissingMethodException at the first call. These tests keep the version honest as
/// TableFormTests does for the layouts: the code the generated text comes from and the signatures it calls are hashed here,
/// and a change fails until the version is bumped or the new hash is recorded, either way on purpose.
/// Not hashed: which movies' blocks are translated (MovieSource; a block with no generated code runs in the interpreter) and
/// what the runtime's methods do inside (the kept code calls the new ones).
/// </summary>
public class UiCodeFormTests
{
    const int RecordedVersion = 7;
    const string RecordedCodeHash = "02a481f6984c5140";
    const string RecordedSurfaceHash = "1bd0ab99a0996cfe";

    const string GeneratorFile = "src/Ms2.UiGen/UiGenerator.cs";
    const string TranslatorFile = "src/Ms2.Swf/Abc/Translator.cs";

    /// <summary>What the generated text comes from: the translator, the reader of the ABC it translates and the file layout around the bodies.</summary>
    static readonly string[] CodeFiles =
        { GeneratorFile, TranslatorFile, "src/Ms2.Swf/Abc/AbcFile.cs", "src/Ms2.Swf/Abc/Disasm.cs" };

    static int Next => UiGenerator.Version == RecordedVersion ? RecordedVersion + 1 : UiGenerator.Version;

    static string Choice(string bumpWhen, string keepWhen, string name, string hash) =>
        "The per-install UI code is keyed by UiGenerator.Version, not by the game build, so pick one:\n" +
        $"(a) {bumpWhen}: set UiGenerator.Version in {GeneratorFile} to {Next}, then set RecordedVersion = {Next} and {name} = \"{hash}\" in " +
        "tests/Ms2.Ui.Tests/UiCodeFormTests.cs (every install builds its UI code again once at setup);\n" +
        $"(b) {keepWhen}: set {name} = \"{hash}\" and leave the version.\nNot sure: (a).";

    [Test]
    public void GeneratorCodeIsHashedAtItsVersion()
    {
        // the version's own number is left out, so the hash of an edit is the same before and after its bump
        var text = string.Concat(CodeFiles.Select(f => f + "\n" + FormGuard.Read(f) + "\n--\n"));
        var version = new Regex(@"public const int Version = \d+;");
        Assert.That(version.Matches(text), Has.Count.EqualTo(1), "UiGenerator.Version not found once");
        var hash = FormGuard.Hash(version.Replace(text, "public const int Version = N;"));

        Assert.That(UiGenerator.Version, Is.GreaterThanOrEqualTo(RecordedVersion), "UiGenerator.Version went down");
        Assert.That(hash == RecordedCodeHash && UiGenerator.Version == RecordedVersion, Is.True,
            $"The UI code generator changed: hash {hash} at UiGenerator.Version {UiGenerator.Version}, recorded hash {RecordedCodeHash} at Version " +
            $"{RecordedVersion} (hashed: {string.Join(", ", CodeFiles.Select(Path.GetFileName))}). " +
            Choice("the edit changes the generated C# of some movie, or the order ConstOperands gives",
                   "the generated C# stays the same (a comment, a rename, a speed-up, the statistics, the references)", nameof(RecordedCodeHash), hash));
    }

    [Test]
    public void RuntimeMembersTheGeneratedCodeCallsAreHashedAtTheVersion()
    {
        var lines = Surface();
        var hash = FormGuard.Hash(string.Join("\n", lines));
        Assert.That(UiGenerator.Version, Is.GreaterThanOrEqualTo(RecordedVersion), "UiGenerator.Version went down");
        Assert.That(hash == RecordedSurfaceHash && UiGenerator.Version == RecordedVersion, Is.True,
            $"The runtime members the generated UI code calls changed: hash {hash} at UiGenerator.Version {UiGenerator.Version}, recorded hash " +
            $"{RecordedSurfaceHash} at Version {RecordedVersion}. " +
            Choice("a member was renamed, removed or made less visible, or its parameters, return type or constant value changed (the kept code was " +
                   "compiled against the old one)",
                   "members were only added", nameof(RecordedSurfaceHash), hash) +
            "\nThe members now:\n" + string.Join("\n", lines));
    }

    /// <summary>The surface holds what the translator's text calls, the calls with a number in their name included.</summary>
    [Test]
    public void SurfaceHoldsTheCallsOfTheTranslator()
    {
        var names = Surface().Select(l => Regex.Match(l, @"^\S+ (\S+)").Groups[1].Value).ToHashSet();
        var code = Regex.Replace(FormGuard.Read(TranslatorFile), @"//.*", "");
        var calls = Regex.Matches(code, @"\b(Gen|Rt|rt)\.([A-Z]\w*)(\{)?").ToList();
        Assert.That(calls, Has.Count.GreaterThan(100));
        Assert.Multiple(() =>
        {
            foreach (Match c in calls)
            {
                string type = c.Groups[1].Value == "rt" ? nameof(Runtime) : c.Groups[1].Value, name = $"{type}.{c.Groups[2].Value}";
                Assert.That(c.Groups[3].Success ? names.Any(n => Regex.IsMatch(n, "^" + Regex.Escape(name) + @"\d$")) : names.Contains(name),
                    $"{c.Value}: no such member in the hashed surface");
            }
            foreach (var n in new[] { "AbcMethod.Ctx", "AbcMethod.K", "AbcContext.Rt", "AbcContext.Abc", "AbcFile.Ints", "AbcFile.Doubles",
                                      "AbcFile.Strings", "AsArray..ctor", "AsNamespace..ctor", "AsThrow..ctor", "GeneratedCode.Register", "CompiledBody.Invoke" })
                Assert.That(names, Does.Contain(n));
        });
    }

    /// <summary>
    /// The members generated code can bind to, a line each: every public one of the types made for it (Gen, GeneratedCode,
    /// CompiledBody), and of the runtime's own types those the generator's source names (a name with a number at its end also
    /// where the source writes the number in: CallProperty{b}).
    /// </summary>
    static List<string> Surface()
    {
        var source = Regex.Replace(FormGuard.Read(TranslatorFile) + FormGuard.Read(GeneratorFile), @"//.*", "");
        var words = Regex.Matches(source, @"[A-Za-z_]\w*").Select(m => m.Value).ToHashSet();
        var numbered = Regex.Matches(source, @"([A-Za-z_]\w*)\{").Select(m => m.Groups[1].Value).ToHashSet();
        bool Named(string n) => words.Contains(n) || (char.IsAsciiDigit(n[^1]) && numbered.Contains(n[..^1]));

        var lines = new List<string>();
        foreach (var t in new[] { typeof(Gen), typeof(GeneratedCode), typeof(CompiledBody) }) Add(t, _ => true);
        foreach (var t in new[] { typeof(Rt), typeof(Runtime), typeof(AbcContext), typeof(AbcMethod), typeof(AbcFile) }) Add(t, m => m is not ConstructorInfo && Named(m.Name));
        foreach (var t in new[] { typeof(AsArray), typeof(AsNamespace), typeof(AsThrow) }) Add(t, m => m is ConstructorInfo);
        lines.Sort(StringComparer.Ordinal);
        return lines;

        void Add(Type t, Func<MemberInfo, bool> take)
        {
            string name = t.IsNested ? $"{t.DeclaringType.Name}.{t.Name}" : t.Name;
            lines.Add($"type {name} {(t.IsValueType ? "struct" : t.IsAbstract && t.IsSealed ? "static" : "class")} {(t.IsVisible ? "public" : "hidden")}");
            foreach (var m in t.GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (m is Type nested) { if (t == typeof(Gen)) Add(nested, _ => true); continue; }
                if (!take(m)) continue;
                switch (m)
                {
                    case FieldInfo f:
                        lines.Add($"field {name}.{f.Name} {Static(f.IsStatic)}{f.FieldType}{(f.IsLiteral ? " = " + f.GetRawConstantValue() : "")}");
                        break;
                    case PropertyInfo p:
                        lines.Add($"property {name}.{p.Name} {Static(p.GetAccessors()[0].IsStatic)}{p.PropertyType}{(p.GetMethod?.IsPublic == true ? " get" : "")}{(p.SetMethod?.IsPublic == true ? " set" : "")}");
                        break;
                    case MethodBase b when m is ConstructorInfo || !b.IsSpecialName:
                        lines.Add($"method {name}.{b.Name} {Static(b.IsStatic)}{(b as MethodInfo)?.ReturnType}({string.Join(", ", b.GetParameters().Select(Param))})");
                        break;
                }
            }
        }
        static string Static(bool s) => s ? "static " : "";
        static string Param(ParameterInfo p) =>
            $"{(p.IsIn ? "in " : p.IsOut ? "out " : "")}{p.ParameterType}{(p.HasDefaultValue ? " = " + (p.RawDefaultValue ?? "null") : "")}";
    }
}
