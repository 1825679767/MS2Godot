using Ms2.Avm2;
using Ms2.Swf.Abc;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// The class a type multiname resolves to (<see cref="Interp.TypeClass"/>) is kept per AbcContext only when a script
/// definition gave it: a native-table answer is looked up again, so a script loaded later under the same name comes
/// first, and a script answer stays put when another script with that name loads after it (the first match wins).
/// </summary>
public class TypeClassCacheTests
{
    const string Probe = "TypeProbe";

    static AbcFile Pool(string hash, params string[] names)
    {
        var mns = new Multiname[names.Length + 1];
        mns[0] = new Multiname { Kind = 0, Name = "*" };
        for (int i = 0; i < names.Length; i++) mns[i + 1] = new Multiname { Kind = 0x07, Name = names[i] };   // public QName
        return new AbcFile
        {
            Ints = new int[1], Uints = new uint[1], Doubles = new double[1], Strings = new[] { "" },
            Namespaces = new[] { new Namespace { Name = "*" } }, NsSets = new[] { Array.Empty<int>() },
            Multinames = mns, Methods = Array.Empty<MethodInfo>(),
            Instances = Array.Empty<InstanceInfo>(), Classes = Array.Empty<ClassInfo>(), Scripts = Array.Empty<ScriptInfo>(),
            Hash = hash,
        };
    }

    /// <summary>A script defining <see cref="Probe"/> as a slot its init sets to the global class named <paramref name="value"/>.</summary>
    static AbcFile ProbeScript(string hash, string value)
    {
        var abc = Pool(hash, Probe, value);
        abc.Methods = new[]
        {
            // getlocal0, pushscope, getlocal0, getlex [2], initproperty [1], returnvoid
            new MethodInfo { Index = 0, ParamTypes = Array.Empty<int>(),
                Body = new MethodBody { Method = 0, MaxStack = 2, LocalCount = 1, MaxScopeDepth = 1,
                    Code = new byte[] { 0xD0, 0x30, 0xD0, 0x60, 0x02, 0x68, 0x01, 0x47 } } },
        };
        abc.Scripts = new[] { new ScriptInfo { Init = 0, Traits = { new Trait { Name = 1, Kind = TraitKind.Slot, SlotId = 1 } } } };
        return abc;
    }

    [Test]
    public void AScriptLoadedAfterANativeAnswerComesFirstAndTheFirstScriptStays()
    {
        var rt = new Runtime();
        Runtime.Current = rt;
        AsClass native = rt.GetClass("Object"), array = rt.GetClass("Array"), error = rt.GetClass("Error");
        Assert.That(new[] { native, array, error }, Is.All.Not.Null);
        Assert.That(new[] { native, array, error }, Is.Unique);
        rt.DefineGlobal(Probe, native);
        var q = new AbcContext(rt, Pool("typeclass-query", Probe), "query");

        Assert.That(Interp.TypeClass(rt, q, 1), Is.SameAs(native));
        Assert.That(Interp.TypeClass(rt, q, 1), Is.SameAs(native), "asked twice before any script defines the name");

        rt.Load(ProbeScript("typeclass-script-a", "Array"), "a");
        Assert.That(Interp.TypeClass(rt, q, 1), Is.SameAs(array), "a script defined after a native answer comes first");

        rt.Load(ProbeScript("typeclass-script-b", "Error"), "b");
        Assert.That(Interp.TypeClass(rt, q, 1), Is.SameAs(array), "the first script definition keeps winning");
        Assert.That(Interp.TypeClass(rt, q, 1), Is.SameAs(array));
        Assert.That(Interp.TypeClass(rt, new AbcContext(rt, Pool("typeclass-fresh", Probe), "fresh"), 1), Is.SameAs(array),
            "a context with no cache gives the same answer");
    }
}
