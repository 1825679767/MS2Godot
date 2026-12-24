using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The Mushking Royale skins of a player (PC::ApplySkin @gms 0x140ba8f50, CKeyTable @gms 0x14142f870 and 0x14142f830).</summary>
public class SurvivalSkinsTests
{
    [Test]
    public void WithoutASkinEveryItemIsItselfAndTheTailIsTheDefault()
    {
        var s = new SurvivalSkins();
        foreach (int item in new[] { SurvivalSkins.RideItem, SurvivalSkins.GliderItem, 0, 20000001 })
            Assert.That((s.Shown(item), s.Saved(item)), Is.EqualTo((item, item)));
        Assert.That((s.TailId, s.TailCount), Is.EqualTo((SurvivalSkins.DefaultTail, 0)));
    }

    [Test]
    public void ASkinIsShownAndItsDefaultItemSaved()
    {
        var s = new SurvivalSkins();
        s.Apply(new SyncValueMessage(1, 9, [(SurvivalSkins.Tail, "105"), (SurvivalSkins.Ride, "501"), (SurvivalSkins.Glider, "402")]));
        Assert.That((s.Shown(SurvivalSkins.RideItem), s.Shown(SurvivalSkins.GliderItem), s.Shown(7)), Is.EqualTo((501, 402, 7)));
        Assert.That((s.Saved(501), s.Saved(402), s.Saved(7)), Is.EqualTo((SurvivalSkins.RideItem, SurvivalSkins.GliderItem, 7)));
        Assert.That(s.TailId, Is.EqualTo(105));
    }

    [Test]
    public void OneValueIsSetAndATableReplacesAll()
    {
        var s = new SurvivalSkins();
        Assert.That(s.Apply(new SyncValueMessage(0, 9, [(SurvivalSkins.Ride, "501")])), Is.True, "a mount: the slots are filled again");
        Assert.That(s.Apply(new SyncValueMessage(0, 9, [(SurvivalSkins.Tail, "105")])), Is.False, "a tail is in no slot");
        Assert.That((s.Shown(SurvivalSkins.RideItem), s.TailId), Is.EqualTo((501, 105)));
        Assert.That(s.Apply(new SyncValueMessage(1, 9, [])), Is.True);
        Assert.That((s.Shown(SurvivalSkins.RideItem), s.TailId), Is.EqualTo((SurvivalSkins.RideItem, 105)), "the tail keeps the row it was given");
        Assert.That(s.Apply(new SyncValueMessage(2, 0, [])), Is.False);
    }

    [Test]
    public void OnlyATailValueGivesTheTailARow()
    {
        var s = new SurvivalSkins();
        int Given(byte mode, params (int, string)[] values)
        {
            int before = s.TailSkin;
            s.Apply(new SyncValueMessage(mode, 9, values));
            return s.TailSkin - before;
        }
        Assert.That(Given(0, (SurvivalSkins.Tail, "105")), Is.EqualTo(1));
        Assert.That(Given(0, (SurvivalSkins.Tail, "105")), Is.EqualTo(1), "the same row again");
        Assert.That(Given(0, (SurvivalSkins.Ride, "501")), Is.EqualTo(0), "a mount");
        Assert.That(Given(1, (SurvivalSkins.Ride, "501"), (SurvivalSkins.Tail, "105")), Is.EqualTo(1), "a table with a tail");
        Assert.That(Given(1, (SurvivalSkins.Ride, "501")), Is.EqualTo(0), "a table without one");
        Assert.That(s.TailId, Is.EqualTo(105));
    }

    [Test]
    public void APlayerAddedAgainHasOnlyWhatItCameWith()
    {
        var s = new SurvivalSkins();
        s.Apply(new SyncValueMessage(1, 9, [(SurvivalSkins.Ride, "501"), (SurvivalSkins.Tail, "105")]));
        var u = new FieldAddUser { TailParts = 4 };
        u.SurvivalSkins[SurvivalSkins.Glider] = "402";
        s.Apply(u);
        Assert.That((s.Shown(SurvivalSkins.RideItem), s.Shown(SurvivalSkins.GliderItem), s.TailCount), Is.EqualTo((SurvivalSkins.RideItem, 402, 4)));
        Assert.That(s.TailId, Is.EqualTo(SurvivalSkins.DefaultTail));
        s.Clear();
        Assert.That((s.Shown(SurvivalSkins.GliderItem), s.TailCount), Is.EqualTo((SurvivalSkins.GliderItem, 0)));
    }

    [TestCase(true, SurvivalSkins.GliderNpc, false, SurvivalFieldRules.None, ExpectedResult = true, TestName = "The action key uses the glider in every field")]
    [TestCase(true, SurvivalSkins.GliderNpc, true, SurvivalFieldRules.None, ExpectedResult = false, TestName = "The jump key only jumps outside the survival fields")]
    [TestCase(true, SurvivalSkins.GliderNpc, true, SurvivalFieldRules.Solo, ExpectedResult = true, TestName = "The jump key uses the glider on a solo field")]
    [TestCase(true, SurvivalSkins.GliderNpc, true, SurvivalFieldRules.Squad, ExpectedResult = true, TestName = "The jump key uses the glider on a squad field")]
    [TestCase(true, 11400003, false, SurvivalFieldRules.Solo, ExpectedResult = false, TestName = "Another npc has no glider")]
    [TestCase(false, SurvivalSkins.GliderNpc, false, SurvivalFieldRules.None, ExpectedResult = false, TestName = "A Korean session only jumps")]
    public bool LettingGoOfTheGliderNpc(bool global, int npc, bool ownExit, int kind) => SurvivalSkins.LetGoGlides(global, npc, ownExit, kind);
}
