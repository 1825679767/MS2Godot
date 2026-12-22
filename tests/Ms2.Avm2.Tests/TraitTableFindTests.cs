using Ms2.Avm2;
using Ms2Godot.Tests;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// <see cref="TraitTable.Find"/> keeps the answers of earlier lookups; <see cref="TraitTable.Search"/> is the lookup without
/// them. Both must agree at every step: repeats, names that are not there, traits added or replaced afterwards, a subclass's
/// copy, and more names than the kept answers have room for.
/// </summary>
public class TraitTableFindTests
{
    static Binding Method(Ns ns, string local) => new() { Ns = ns, Local = local, Kind = BindingKind.Method };

    static void Same(TraitTable t, Name n, string what)
    {
        for (int i = 0; i < 3; i++) Assert.That(t.Find(n), Is.SameAs(t.Search(n)), $"{what}: {n.Local}");
    }

    [Test]
    public void ANameAddedOrReplacedLaterIsFound()
    {
        var t = new TraitTable();
        t.Set(Method(Ns.Public, "a"));
        var a = Name.Public("a"); var b = Name.Public("b");
        for (int i = 0; i < 40; i++) { Same(t, a, "before"); Same(t, b, "before"); }
        Assert.That(t.Find(b), Is.Null);

        var added = Method(Ns.Public, "b");
        t.Set(added);
        Assert.That(t.Find(b), Is.SameAs(added));
        for (int i = 0; i < 40; i++) { Same(t, a, "added"); Same(t, b, "added"); }

        var replaced = Method(Ns.Public, "a");
        t.Set(replaced);
        Assert.That(t.Find(a), Is.SameAs(replaced));

        var slot = Name.Public("s");
        for (int i = 0; i < 40; i++) Same(t, slot, "slot before");
        var s = t.AddSlot(Ns.Public, "s", 0, 1, null, false);
        Assert.That(t.Find(slot), Is.SameAs(s));
    }

    [Test]
    public void ACopyKeepsItsOwnAnswers()
    {
        var parent = new TraitTable();
        var first = Method(Ns.Public, "m");
        parent.Set(first);
        var m = Name.Public("m"); var late = Name.Public("late");
        for (int i = 0; i < 40; i++) { Same(parent, m, "parent"); Same(parent, late, "parent"); }
        var child = new TraitTable(parent);
        for (int i = 0; i < 40; i++) { Same(child, m, "child"); Same(child, late, "child"); }

        var over = Method(Ns.Public, "m");
        child.Set(over);
        parent.Set(Method(Ns.Public, "late"));
        Assert.That(child.Find(m), Is.SameAs(over));
        Assert.That(parent.Find(m), Is.SameAs(first));
        Assert.That(child.Find(late), Is.Null);
        Assert.That(parent.Find(late), Is.Not.Null);
    }

    /// <summary>One local name in several namespaces: the set decides, so an answer kept for one set never answers another.</summary>
    [Test]
    public void TheNamespaceSetIsPartOfTheQuestion()
    {
        var p = Ns.Get(NsKind.Private, "p"); var q = Ns.Get(NsKind.Private, "q"); var iface = Ns.Get(NsKind.Public, "pkg:IName");
        var t = new TraitTable();
        t.Set(Method(p, "x")); t.Set(Method(q, "x")); t.Set(Method(Ns.Public, "y"));
        var names = new List<Name>();
        foreach (var local in new[] { "x", "y", "z", "" })
            foreach (var set in new[] { new[] { p }, new[] { q }, new[] { Ns.Public }, new[] { q, p }, new[] { iface }, Array.Empty<Ns>(), new[] { Ns.AS3 } })
                names.Add(new Name(local, set));
        for (int i = 0; i < 40; i++) foreach (var n in names) Same(t, n, "set " + n.Set.Length);
        Assert.That(t.Find(default), Is.Null);
    }

    /// <summary>Random traits and lookups against the plain search, with more names than the kept answers can hold.</summary>
    [Test]
    public void EveryAnswerIsTheSearchsAnswer()
    {
        var rnd = new Random(1);
        var spaces = new[] { Ns.Public, Ns.AS3, Ns.Protected, Ns.Get(NsKind.Private, "a"), Ns.Get(NsKind.Internal, "pkg"), Ns.Get(NsKind.Public, "pkg:IThing") };
        var names = new Name[600];
        for (int i = 0; i < names.Length; i++)
        {
            var set = new Ns[1 + rnd.Next(4)];
            for (int j = 0; j < set.Length; j++) set[j] = spaces[rnd.Next(spaces.Length)];
            names[i] = new Name("n" + rnd.Next(200), set);       // a new string each time: equal names from different objects
        }
        var tables = new List<TraitTable> { new() };
        for (int step = 0; step < 60_000; step++)
        {
            var t = tables[rnd.Next(tables.Count)];
            if (step % 97 == 0) t.Set(Method(spaces[rnd.Next(spaces.Length)], "n" + rnd.Next(200)));
            if (step % 5000 == 0) tables.Add(new TraitTable(t));
            var n = names[rnd.Next(step % 2 == 0 ? 20 : names.Length)];
            if (!ReferenceEquals(t.Find(n), t.Search(n))) Assert.Fail($"step {step}: {n.Local}");
        }
    }

    [Test]
    public void ARepeatAllocatesNothing()
    {
        var t = new TraitTable();
        for (int i = 0; i < 50; i++) t.Set(Method(Ns.Public, "m" + i));
        var names = new[] { Name.Public("m1"), Name.Public("m2"), Name.Public("none") };
        long bytes = Alloc.Least(() => { for (int i = 0; i < 500; i++) foreach (var n in names) t.Find(n); });
        Assert.That(bytes, Is.EqualTo(0));
    }
}
