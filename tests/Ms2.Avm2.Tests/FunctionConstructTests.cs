using Ms2.Avm2;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>new f() on a plain function (Instances::FunctionBase::Construct @0x142407230, sfr_as3_03.cpp:2098).</summary>
public class FunctionConstructTests
{
    static AsPlainFunction Function(Runtime rt, Func<object, object[], object> body)
    {
        var f = new AsPlainFunction(rt, new NativeMethod("f", body));
        var proto = new AsObject(rt.ObjectClass);
        proto.SetDynamic("shared", "p");
        f.SetDynamic("prototype", proto);
        return f;
    }

    [Test]
    public void OnlyTheKeysTheBodyWroteAreThere()
    {
        var rt = new Runtime();
        var o = Function(rt, (self, _) => { ((AsObject)self).SetDynamic("own", 1); return Rt.Undef; }).Construct(Array.Empty<object>());
        Assert.That(o.HasDynamic("__proto__"), Is.False);
        Assert.That(o.GetDynamic("own"), Is.EqualTo(1));
        Assert.That(rt.GetProperty(o, Name.Public("shared")), Is.EqualTo("p"), "the prototype is still read through");
    }

    [Test]
    public void TheReturnedObjectIsNotTheResult()
    {
        var rt = new Runtime();
        var other = new AsObject(rt.ObjectClass);
        AsObject made = null;
        var o = Function(rt, (self, _) => { made = (AsObject)self; return other; }).Construct(Array.Empty<object>());
        Assert.That(o, Is.SameAs(made).And.Not.SameAs(other));
    }
}
