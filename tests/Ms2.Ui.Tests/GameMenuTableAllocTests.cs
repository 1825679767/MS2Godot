using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class GameMenuTests
{
    /// <summary>A guide arrow on a game menu child resolves the entry through the table every frame (MenuChildPos:
    /// FindByName, IsChild, FindTopId): the lookups allocate nothing. Their closures were 0.8 GB over a 35 min play.</summary>
    [Test]
    [GameData]
    public void MenuTableLookupsAllocateNothing()
    {
        var t = GameMenuTable.Load(Packs(), FeatureOn);
        GameMenuItem top = null; GameMenuDef def = null;
        foreach (var i in t.TopItems())
            foreach (var c in i.Children)
                if (def == null && t.Find(c.Id) is { } d) { top = i; def = d; }
        Assert.That(def, Is.Not.Null, "a registered child entry");
        Assert.That(t.FindTopId(def.Id), Is.EqualTo(top.Id));
        Assert.That(t.IsChild(def.Id), Is.True);
        Assert.That(t.IsChild(top.Id), Is.False);
        Assert.That(t.FindTopItem(top.Id), Is.SameAs(top));
        Assert.That(t.FindByName(def.Name)?.Name, Is.EqualTo(def.Name));
        Assert.That(t.FindIdByUiId(def.UiId), Is.Not.Zero);

        bool any = false;
        long Run()
        {
            long b = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                any ^= t.IsChild(def.Id);
                any ^= t.FindTopId(def.Id) == top.Id;
                any ^= t.FindTopItem(top.Id) != null;
                any ^= t.FindByName(def.Name) != null;
                any ^= t.FindIdByUiId(def.UiId) != 0;
            }
            return GC.GetAllocatedBytesForCurrentThread() - b;
        }
        Run();
        Assert.That(Alloc.Least(Run), Is.Zero, $"bytes over 100 frames of lookups ({any})");
    }
}
