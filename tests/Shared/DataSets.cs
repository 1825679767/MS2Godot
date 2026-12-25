using System.Reflection;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;
using NUnit.Framework.Internal.Builders;

namespace Ms2Godot.Tests;

/// <summary>
/// The game data sets one test run covers: the KMS data in MS2_DATA, the GMS2 data in MS2_GMS2_DATA and, when that variable is
/// set, the Chinese data in MS2_CMS2_DATA. A fixture that reads
/// game data is marked <see cref="DataFixtureAttribute"/> and its data tests <see cref="GameDataAttribute"/>; the fixture is then
/// built once per data set (Name(kms), Name(gms2)) holding the data tests, and once more under its plain name holding the
/// tests that read no data, so those run once. Each build is its own instance of the class, so instance fields are per data set.
/// A data test reads its data set's folder with <see cref="Dir"/>; a set whose variable is unset is ignored as a whole.
/// </summary>
public static class DataSets
{
    /// <summary>The data sets in run order: name (the fixture suffix) and the environment variable that holds the folder.</summary>
    public static readonly (string Name, string Var)[] All = [("kms", "MS2_DATA"), ("gms2", "MS2_GMS2_DATA"), .. IsSet(Cms2Var) ? [("cms2", Cms2Var)] : Array.Empty<(string, string)>()];

    /// <summary>The Chinese data, a set of its own only in a run that names its folder: the other runs build no fixture for it.</summary>
    public const string Cms2Var = "MS2_CMS2_DATA";

    static bool IsSet(string variable) => Environment.GetEnvironmentVariable(variable) is { Length: > 0 } d && Directory.Exists(d);

    internal const string Property = "DataSet";

    /// <summary>The data set whose fixture is being built, so a test case source reads that set's data.</summary>
    [ThreadStatic] internal static string Building;

    /// <summary>The data set of the running test ("kms", "gms2"), or of the fixture being built; null in a test that reads no data.</summary>
    public static string Name
    {
        get
        {
            for (ITest t = TestExecutionContext.CurrentContext.CurrentTest; t != null; t = t.Parent)
                if (t.Properties.ContainsKey(Property)) return (string)t.Properties.Get(Property);
            return Building;
        }
    }

    /// <summary>0 outside a data test, else 1 + the set's place in <see cref="All"/>.</summary>
    internal static int Index => Name is { } n ? 1 + Array.FindIndex(All, s => s.Name == n) : 0;

    /// <summary>The variable that names the running test's data folder.</summary>
    public static string Var => VarOf(Name ?? throw NotADataTest());

    public static string VarOf(string name) => All.First(s => s.Name == name).Var;

    /// <summary>
    /// The running data test's data folder; the test is ignored when its variable is unset or names no folder. Throws in a
    /// test that is not a data test (its fixture is not a <see cref="DataFixtureAttribute"/> or it lacks <see cref="GameDataAttribute"/>),
    /// so no test reads one data set unseen; with MS2_DATA_READERS_OUT set the test's name is also appended to that file,
    /// which a test's own catch clauses cannot hide.
    /// </summary>
    public static string Dir()
    {
        if (Name is not { } n) throw NotADataTest();
        var v = VarOf(n);
        var d = Environment.GetEnvironmentVariable(v);
        if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) Assert.Ignore($"{v} is not set");
        return d;
    }

    /// <summary>The folder in <paramref name="variable"/>, for the few data tests that compare the two data sets in one test; the test is
    /// ignored when it is unset.</summary>
    public static string DirOf(string variable)
    {
        if (Name == null) throw NotADataTest();
        var d = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) Assert.Ignore($"{variable} is not set");
        return d;
    }

    /// <summary>True in the "GMS2 env" some runs use: the KMS slot (MS2_DATA) names the same folder as the GMS2 slot (MS2_GMS2_DATA), so the
    /// KMS build of a fixture reads GMS2 data. It compares the two paths only: when both variables name the KMS folder it is also true, and
    /// the KMS asserts then skip with a GMS2 reason (a dev-only setup).</summary>
    public static bool KmsSlotHoldsGms2Data
    {
        get
        {
            var kms = Environment.GetEnvironmentVariable(All[0].Var);
            var gms2 = Environment.GetEnvironmentVariable(All[1].Var);
            if (string.IsNullOrEmpty(kms) || string.IsNullOrEmpty(gms2)) return false;
            static string Full(string d) => Path.GetFullPath(d).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(Full(kms), Full(gms2), StringComparison.Ordinal);
        }
    }

    /// <summary>True when the running data test reads KMS data: its set is the KMS one, or the Chinese one (the same build's tables and movies), and the KMS slot does not hold the GMS2 data. The
    /// condition for an assertion on KMS rows inside a test that runs on both sets.</summary>
    public static bool HoldsKmsData => Name == "cms2" || Name == All[0].Name && !KmsSlotHoldsGms2Data;

    /// <summary>The voice language of the banks a data set's Sound folder holds: 0 Korean, 3 Chinese, else 2 English.</summary>
    public static int VoiceLanguage(string soundDir) =>
        File.Exists(Path.Combine(soundDir, "MS2Sound_Voice_Kor_def.fsb")) ? 0 : File.Exists(Path.Combine(soundDir, "MS2Sound_Voice_cn.fsb")) ? 3 : 2;

    /// <summary>True when <paramref name="packs"/> is the later GMS2 build (the Steam depot, after the 2021 GMS2 set): NA data whose feature
    /// list turns LithBalance_01 on (table/feature.xml NA="47"; the 2021 set and the KMS data have no such row, so it is off there). The one
    /// switch for an expected value that differs on that build only, told by the data, not by the variable that named it.</summary>
    public static bool IsLaterGms2Build(Ms2.Formats.Pack.PackSet packs) =>
        Ms2.Ui.LobbyFeatures.LocaleOf(packs) == "NA" && Ms2.Ui.LobbyFeatures.IsEnabledByName(packs, "LithBalance_01");

    /// <summary>For a test of what the KMS data holds: ignored when the KMS slot (MS2_DATA) names the same folder as the GMS2 slot
    /// (MS2_GMS2_DATA), the "GMS2 env" some runs use. Its expectations are KMS rows, tables or files that GMS2 data does not have, and the
    /// GMS2 build of the same fixture covers that data. A no-op in the GMS2 build and when the two slots differ.</summary>
    public static void IgnoreWhenKmsSlotHoldsGms2Data(string reason)
    {
        if (Name != All[0].Name) return;
        if (KmsSlotHoldsGms2Data) Assert.Ignore($"{reason} (MS2_DATA holds the GMS2 data)");
    }

    static readonly object readersLock = new();

    static Exception NotADataTest()
    {
        var name = TestExecutionContext.CurrentContext.CurrentTest?.FullName ?? "(no test)";
        if (Environment.GetEnvironmentVariable("MS2_DATA_READERS_OUT") is { Length: > 0 } path)
            lock (readersLock) File.AppendAllText(path, name + "\n");
        return new InvalidOperationException($"{name} reads game data: its fixture needs [DataFixture] and the test [GameData]");
    }
}

/// <summary>
/// One value per data set, for a static field that holds what a test read from its data set (a pack set, the game tables):
/// a field filled by the KMS fixture would otherwise hand KMS data to the GMS2 one. Tests that read no data share a slot of their own.
/// </summary>
public sealed class PerDataSet<T> : IPerDataSet
{
    readonly T[] slots = new T[DataSets.All.Length + 1];

    void IPerDataSet.Drop(int index) => slots[index] = default;

    public T Value
    {
        get => slots[DataSets.Index];
        set => slots[DataSets.Index] = value;
    }
}

/// <summary>A <see cref="PerDataSet{T}"/> slot the fixture's end drops (see <see cref="DataFixtureAttribute"/>).</summary>
interface IPerDataSet
{
    void Drop(int index);
}

/// <summary>Marks a test (with [Test], [TestCase] or [TestCaseSource]) of a <see cref="DataFixtureAttribute"/> fixture as one that reads
/// game data: it runs once per data set, or only on the sets named (a test of what one version's data holds). NUnit finds setup methods
/// without the method filter, so a setup runs in every build that has tests: a fixture whose setup reads data has all its tests marked
/// (in the plain build <see cref="DataSets.Dir"/> throws and names the fixture).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class GameDataAttribute(params string[] sets) : Attribute
{
    public IReadOnlyList<string> Sets { get; } = sets;

    public bool RunsOn(string set) => Sets.Count == 0 || Sets.Contains(set);
}

/// <summary>A [TestCase] whose first argument is a data set's variable (MS2_DATA, MS2_GMS2_DATA) and whose other arguments are what
/// that set's data is expected to hold: built only into the fixture of that data set. A variable that is no data set's (an extra
/// data folder such as MS2_KMS2_DEV_DATA, read with <see cref="DataSets.DirOf"/>) is built into the first set's fixture only. The test
/// also carries <see cref="GameDataAttribute"/>.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class DataCaseAttribute(params object[] arguments) : TestCaseAttribute(arguments), ITestBuilder
{
    IEnumerable<TestMethod> ITestBuilder.BuildFrom(IMethodInfo method, Test suite)
    {
        var set = DataSets.Name;
        // Built outside a data set's fixture: the test lacks [GameData] or its class lacks [DataFixture] (a marked test of a data
        // fixture is built only inside a set). That used to build nothing, so the test silently never ran; now it is reported.
        if (set == null) return [NotRunnable(method, suite, "a [DataCase] test needs [GameData] and a [DataFixture] class: it is built for no data set and would never run")];
        if (Arguments.Length == 0 || Arguments[0] is not string v) return [NotRunnable(method, suite, "a [DataCase]'s first argument is the data set's variable (MS2_DATA, MS2_GMS2_DATA)")];
        if (v == DataSets.Cms2Var && set != "cms2") return [];
        bool own = DataSets.All.Any(s => s.Var == v) ? v == DataSets.VarOf(set) : set == DataSets.All[0].Name;
        return own ? BuildFrom(method, suite) : [];
    }

    TestMethod NotRunnable(IMethodInfo method, Test suite, string reason)
    {
        var parms = new TestCaseParameters(Arguments) { RunState = RunState.NotRunnable };
        parms.Properties.Set(PropertyNames.SkipReason, reason);
        return new NUnitTestCaseBuilder().BuildTestMethod(method, suite, parms);
    }
}

/// <summary>Builds the fixture once per data set for its <see cref="GameDataAttribute"/> tests, and once under its plain name for the rest
/// (see <see cref="DataSets"/>). Takes the place of [TestFixture]; a fixture with constructor arguments names a static property or
/// method of the class in <see cref="Source"/> (as [TestFixtureSource] would) and is built so for each of its values.
/// When a data set's build ends, what the class's static <see cref="PerDataSet{T}"/> fields hold for that set is dropped: one run
/// covers both sets, and the KMS fixture's packs and tables would otherwise stay for the rest of the run beside the GMS2 ones.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class DataFixtureAttribute : NUnitAttribute, IFixtureBuilder2, ITestAction
{
    public ActionTargets Targets => ActionTargets.Suite;

    public void BeforeTest(ITest test) { }

    /// <summary>Called with the fixture when a build of a [DataFixture] class ends, after its <see cref="PerDataSet{T}"/> slots are
    /// dropped: for what a test helper keeps per fixture (the Ui tests' movie sources).</summary>
    public static event Action<ITest> Ended;

    public void AfterTest(ITest test)
    {
        try { DropSlots(test); }
        finally { Ended?.Invoke(test); }
    }

    static void DropSlots(ITest test)
    {
        if (test.TypeInfo?.Type is not { } type || !test.Properties.ContainsKey(DataSets.Property)) return;
        int index = 1 + Array.FindIndex(DataSets.All, s => s.Name == (string)test.Properties.Get(DataSets.Property));
        const BindingFlags statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (var types = new Stack<Type>([type]); types.TryPop(out var t);)
        {
            foreach (var f in t.GetFields(statics))
                if (f.GetValue(null) is IPerDataSet slot) slot.Drop(index);
            foreach (var n in t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                if (!n.ContainsGenericParameters) types.Push(n);
        }
    }

    /// <summary>A static member of the class giving the constructor's argument (or an object[] of arguments) per build, or null.</summary>
    public string Source { get; set; }

    public IEnumerable<TestSuite> BuildFrom(ITypeInfo typeInfo) => BuildFrom(typeInfo, AnyMethod.Instance);

    public IEnumerable<TestSuite> BuildFrom(ITypeInfo typeInfo, IPreFilter filter)
    {
        var builder = new NUnitTestFixtureBuilder();
        foreach (var args in Arguments(typeInfo.Type))
        {
            var label = args == null ? "" : string.Join(",", args) + ",";
            var plainParams = new TestFixtureParameters(args ?? []) { TestName = args == null ? null : $"{typeInfo.Name}({label.TrimEnd(',')})" };
            var plain = args == null ? builder.BuildFrom(typeInfo, new Kind(filter, set: null)) : builder.BuildFrom(typeInfo, new Kind(filter, set: null), plainParams);
            Scope(plain, typeInfo);
            if (plain.HasChildren) yield return plain;
            foreach (var (name, v) in DataSets.All)
            {
                var p = new TestFixtureParameters(args ?? []) { TestName = $"{typeInfo.Name}({label}{name})" };
                p.Properties.Set(DataSets.Property, name);
                TestSuite suite;
                DataSets.Building = name;
                try { suite = builder.BuildFrom(typeInfo, new Kind(filter, name), p); }
                finally { DataSets.Building = null; }
                if (!suite.HasChildren) continue;
                Scope(suite, typeInfo);
                var dir = Environment.GetEnvironmentVariable(v);
                if (suite.RunState == RunState.Runnable && (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)))
                {
                    suite.RunState = RunState.Ignored;
                    suite.Properties.Set(PropertyNames.SkipReason, $"{v} is not set");
                }
                yield return suite;
            }
        }
    }

    /// <summary>The class's [NonParallelizable] or [Parallelizable] on a suite built here: the fixture builder does not put it on
    /// them (no ParallelScope on the built suites), so a [NonParallelizable] class's data set builds ran on the parallel workers,
    /// beside each other and the rest.</summary>
    static void Scope(TestSuite suite, ITypeInfo typeInfo)
    {
        if (suite.Properties.ContainsKey(PropertyNames.ParallelScope)) return;
        foreach (var a in typeInfo.GetCustomAttributes<ParallelizableAttribute>(true)) a.ApplyToTest(suite);
    }

    IEnumerable<object[]> Arguments(Type type)
    {
        if (Source == null) { yield return null; yield break; }
        const BindingFlags any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;
        var m = (MemberInfo)type.GetProperty(Source, any) ?? type.GetMethod(Source, any, Type.EmptyTypes)
            ?? throw new InvalidOperationException($"{type.Name}: no static {Source} for [DataFixture(Source)]");
        var values = (System.Collections.IEnumerable)(m is PropertyInfo pi ? pi.GetValue(null) : ((MethodInfo)m).Invoke(null, null));
        foreach (var v in values) yield return v as object[] ?? [v];
    }

    sealed class AnyMethod : IPreFilter
    {
        public static readonly AnyMethod Instance = new();
        public bool IsMatch(Type type) => true;
        public bool IsMatch(Type type, MethodInfo method) => true;
    }

    /// <summary>The data tests that run on <c>set</c>, or with a null set the other tests.</summary>
    sealed class Kind(IPreFilter inner, string set) : IPreFilter
    {
        public bool IsMatch(Type type) => inner.IsMatch(type);

        public bool IsMatch(Type type, MethodInfo method)
        {
            if (!inner.IsMatch(type, method)) return false;
            bool isTest = method.GetCustomAttributes(true).Any(a => a is ITestBuilder or ISimpleTestBuilder);
            var reads = method.GetCustomAttribute<GameDataAttribute>(true);
            if (set == null) return reads == null;
            return isTest ? reads != null && reads.RunsOn(set) : true;
        }
    }
}
