using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A quick slot drawn without its movie: what it marks to be drawn again, and what of it moves with time.</summary>
public class NativeSlotTests
{
    static List<(string, object)> Members(string icon = "a.png", bool gray = false, int count = 0, string key = "1", int recharge = -1, float total = 5, float remain = 0)
    {
        var d = new List<(string, object)> { ("itemGrade", 0), ("iconPath", icon), ("grayColor", gray), ("itemCount", count), ("shortcutKey", key) };
        if (recharge >= 0) d.Add(("rechargeRemainCount", recharge));
        d.Add(("totalTime", total));
        d.Add(("remainTime", remain));
        return d;
    }

    static NativeSlot Shown(List<(string, object)> members)
    {
        var s = new NativeSlot(null);
        s.Show(members);
        s.Step(1000);                                                           // its first icon has come in
        s.TakeMarks();
        return s;
    }

    [Test]
    public void ASlotGetsItsPlaceFromItsOwner()
    {
        int told = 0;
        var s = new NativeSlot(() => told++);
        s.TakeMarks();
        s.PlaceAt(68, -10, 1.5);
        Assert.That((s.X, s.Y, s.Scale, s.Shown), Is.EqualTo((68.0, -10.0, 1.5, true)));
        Assert.That(s.TakeMarks(), Is.EqualTo(NativeSlot.Marks.Place), "what it shows is not drawn again");
        s.PlaceAt(68, -10, 1.5);
        Assert.That((s.Marked, told), Is.EqualTo((NativeSlot.Marks.None, 1)));
        s.PlaceAt(68, -10, 1.5, false);
        Assert.That((s.Shown, s.Marked), Is.EqualTo((false, NativeSlot.Marks.Place)));
    }

    [Test]
    public void WhatNobodyDrawsStillMoves()
    {
        var row = new NativeSlotRow(2);
        row.Step(16);                                                           // no canvas takes the marks
        row.Views[1].TweenIcon();
        row.Step(NativeSlot.TweenMs);
        Assert.That(row.Views[1].IconScale, Is.EqualTo(NativeSlot.TweenLeast).Within(1e-9));
        row.Step(NativeSlot.TweenMs);
        Assert.That(row.Slots[1].Moves, Is.False);
    }

    [Test]
    public void OnlyWhatChangedIsMarked()
    {
        var s = Shown(Members());
        Assert.That((s.Key, s.Gray, s.Recharge, s.Look.Icon), Is.EqualTo(("1", false, -1, "a.png")));
        s.Show(Members(gray: true));
        Assert.That((s.TakeMarks(), s.Gray), Is.EqualTo((NativeSlot.Marks.Look, true)), "the lock belongs to the look");
        s.Show(Members(gray: true, key: "Q"));
        Assert.That(s.TakeMarks() & ~NativeSlot.Marks.Look, Is.EqualTo(NativeSlot.Marks.Key));
        s.Show(Members(gray: true, key: "Q", recharge: 2));
        Assert.That(s.TakeMarks() & ~NativeSlot.Marks.Look, Is.EqualTo(NativeSlot.Marks.Recharge | NativeSlot.Marks.Flash | NativeSlot.Marks.Clock));
        Assert.That(s.Recharge, Is.EqualTo(2));
        s.Show(Members(gray: true, key: "Q", recharge: 2, total: 5, remain: 4));
        Assert.That(s.TakeMarks() & ~NativeSlot.Marks.Look, Is.EqualTo(NativeSlot.Marks.Clock | NativeSlot.Marks.Recharge), "the gauge turns with the disc");
        Assert.That((s.Remain, s.Total), Is.EqualTo((4f, 5f)));
    }

    /// <summary>After a frame that took long the engine gives less time than went by.</summary>
    [Test]
    public void ACooldownTakesTheRealTime()
    {
        var row = new NativeSlotRow(2);
        row.Views[0].StartCooldown(10, 10);
        row.Views[1].TweenIcon();
        row.Step(NativeSlot.TweenMs, 4000);
        Assert.That(row.Slots[0].Remain, Is.EqualTo(6).Within(1e-4));
        Assert.That(row.Slots[1].IconScale, Is.EqualTo(NativeSlot.TweenLeast).Within(1e-9), "the movements go by the frames");
        row.Step(16, 7000);
        Assert.That((row.Slots[0].Remain, row.Slots[0].ReadyMs), Is.EqualTo((0f, -1.0)));
        row.Views[0].EndCooldown();
        Assert.That(row.Slots[0].ReadyMs, Is.EqualTo(0));
    }

    [Test]
    public void TheIconOfAClickedSlotShrinksAndGrowsBack()
    {
        var s = Shown(Members());
        Assert.That((s.IconScale, s.Moves), Is.EqualTo((1.0, false)));
        s.TweenIcon();
        s.Step(50);
        Assert.That(s.IconScale, Is.EqualTo(0.9).Within(1e-9));
        s.Step(50);
        Assert.That(s.IconScale, Is.EqualTo(NativeSlot.TweenLeast).Within(1e-9));
        s.Step(50);
        Assert.That(s.IconScale, Is.EqualTo(0.9).Within(1e-9));
        s.Step(50);
        Assert.That((s.IconScale, s.Moves), Is.EqualTo((1.0, false)));
        Assert.That(s.TakeMarks(), Is.EqualTo(NativeSlot.Marks.Icon), "the icon only moves, it is not drawn again");
    }

    [Test]
    public void AnotherIconComesInLikeAClickedOne()
    {
        var s = Shown(Members());
        s.Show(Members("b.png"));
        Assert.That(s.Moves, Is.True);
        s.Step(1000);
        s.Show(Members("b.png", count: 3));
        s.Show(Members(""));
        Assert.That(s.Moves, Is.False, "the same icon, and none");
        s.SetElement(1, "c.png", false);
        Assert.That((s.Moves, s.Element), Is.EqualTo((true, (uint?)1)));
    }

    [Test]
    public void AnIconOnItsWayGoesOnAsItIs()
    {
        var s = Shown(Members());
        s.TweenIcon();
        s.Step(50);
        s.TweenIcon();
        s.Show(Members("b.png"));
        Assert.That(s.IconScale, Is.EqualTo(0.9).Within(1e-9));
        s.Step(150);
        Assert.That(s.Moves, Is.False);
    }

    [Test]
    public void ADraggedIconIsDarkAndMovesAtBothEnds()
    {
        var s = Shown(Members());
        s.TakeMarks();
        foreach (bool on in new[] { true, false })
        {
            s.SetDragged(on);
            Assert.That((s.Dragged, s.TakeMarks()), Is.EqualTo((on, NativeSlot.Marks.Look | NativeSlot.Marks.Icon)));
            s.Step(100);
            Assert.That(s.IconScale, Is.EqualTo(0.8).Within(1e-9));
            s.Step(100);
            Assert.That(s.Moves, Is.False);
            s.TakeMarks();
            s.SetDragged(on);
            Assert.That(s.TakeMarks(), Is.EqualTo(NativeSlot.Marks.None));
        }
    }

    [Test]
    public void DataWithoutACooldownLightsASlotThatHoldsSomething()
    {
        var s = Shown(Members());
        s.Show(Members(total: 2));
        Assert.That(s.ReadyMs, Is.EqualTo(-1), "a skill with a cooldown that is over");
        s.Show(Members(total: 0));
        Assert.That(s.ReadyFrame, Is.EqualTo(NativeSlot.ReadyFirst));
        s.Step(100);
        s.Show(Members(total: 0));
        Assert.That(s.ReadyMs, Is.EqualTo(100), "a light on its way goes on");
        s.Step(1000);
        s.Show(Members("", total: 0));
        Assert.That(s.ReadyMs, Is.EqualTo(-1), "an empty slot");
    }

    [Test]
    public void AChangedNumberOfUsesFlashes()
    {
        var s = Shown(Members());
        s.Show(Members(recharge: 1));
        Assert.That(s.FlashMs, Is.EqualTo(0));
        s.Step(200);
        s.Show(Members(recharge: 1));
        Assert.That(s.FlashMs, Is.EqualTo(200).Within(1e-9), "the same number goes on");
        s.Step(1000);
        Assert.That((s.FlashMs, s.Moves), Is.EqualTo((-1.0, false)));
        s.Show(Members());
        Assert.That(s.Recharge, Is.EqualTo(-1));
        s.Show(Members(recharge: 1));
        Assert.That(s.Moves, Is.False, "the number it showed last, though it showed none in between");
        s.Show(Members(recharge: 2));
        Assert.That(s.Moves, Is.True);
    }

    [Test]
    public void TheFirstNumberOfUsesFlashesOnlyWhenItIsNotZero()
    {
        var s = Shown(Members());
        s.Show(Members(recharge: 0));
        Assert.That((s.Recharge, s.Moves), Is.EqualTo((0, false)), "the clip's own text is 0");
    }

    [Test]
    public void ACooldownRunsDownAndItsEndLightsTheSlotOnce()
    {
        var s = Shown(Members());
        s.StartCooldown(2, 4);
        Assert.That(s.TakeMarks(), Is.EqualTo(NativeSlot.Marks.Clock));
        s.Step(500);
        Assert.That(s.Remain, Is.EqualTo(1.5f).Within(1e-4));
        s.TakeMarks();
        s.EndCooldown();
        Assert.That((s.Remain, s.ReadyMs), Is.EqualTo((0f, 0.0)));
        Assert.That(s.TakeMarks(), Is.EqualTo(NativeSlot.Marks.Clock | NativeSlot.Marks.Ready));
        s.Step(NativeSlot.ReadyLength);
        Assert.That((s.ReadyMs, s.Moves), Is.EqualTo((-1.0, false)));
        s.EndCooldown();
        Assert.That(s.ReadyMs, Is.EqualTo(-1), "it is said again: the cooldown is long over");
        s.StartCooldown(1, 1);
        s.EndCooldown();
        s.Step(100);
        s.StartCooldown(1, 1);
        Assert.That((s.ReadyMs, s.Remain), Is.EqualTo((100.0, 1f)), "a new cooldown leaves the light on its way");
        s.StartCooldown(0, 4);
        Assert.That(s.Remain, Is.Zero, "one with nothing left takes the clock away");
    }

    [Test]
    public void ACooldownThatRanOutByItselfStillLightsOnTheWordOfItsEnd()
    {
        var s = Shown(Members());
        s.StartCooldown(1, 1);
        s.Step(1010);
        Assert.That((s.Remain, s.ReadyMs), Is.EqualTo((0f, -1.0)));
        s.EndCooldown();
        Assert.That(s.ReadyMs, Is.Zero, "the word comes a frame later");
        s.Step(1000);
        s.StartCooldown(1, 1);
        s.Step(1010);
        s.Step(200);
        s.EndCooldown();
        Assert.That((s.ReadyMs, s.Moves), Is.EqualTo((-1.0, false)));
    }

    /// <summary>A replaced skill's slot is told of its element, and that it does not cool down, with every refresh.</summary>
    [Test]
    public void AnEndWithoutACooldownLightsNothing()
    {
        var s = Shown(Members());
        s.SetElement(1, "a.png", false);
        s.EndCooldown();
        Assert.That((s.ReadyMs, s.Moves), Is.EqualTo((-1.0, false)));
    }

    [Test]
    public void AnEmptySlotShowsNoCooldownOfItsData()
    {
        var s = Shown(Members("", remain: 3));
        Assert.That(s.Remain, Is.Zero);
    }

    [Test]
    public void ARowTellsItsCanvasOnceAndRestsWhileNothingMoves()
    {
        var row = new NativeSlotRow(3);
        int told = 0;
        row.Changed = () => told++;
        foreach (var s in row.Slots) s.TakeMarks();
        row.Drawn();
        row.Views[0].TweenIcon();
        row.Views[2].StartCooldown(1, 1);
        Assert.That((told, row.Dirty), Is.EqualTo((1, true)));
        row.Step(200);
        Assert.That(row.Slots[0].Moves, Is.False);
        Assert.That(row.Slots[2].Remain, Is.EqualTo(0.8f).Within(1e-4), "a slot's time goes on though nothing drew the row");
        foreach (var s in row.Slots) s.TakeMarks();
        row.Drawn();
        row.Step(1000);
        row.Step(1000);
        Assert.That((told, row.Slots[2].Remain), Is.EqualTo((2, 0f)));
    }

    [Test]
    public void TellingASlotTheSameAgainAllocatesNothing()
    {
        var row = new NativeSlotRow(1);
        var members = Members(count: 12);
        IQuickSlotView view = row.Views[0];
        object count = 12;
        view.Show(members);
        long bytes = Alloc.Least(() =>
        {
            for (int k = 0; k < 200; k++)
            {
                members[3] = ("itemCount", count);
                view.Show(members);
                view.TweenIcon();
                row.Step(16);
            }
        });
        Assert.That(bytes, Is.Zero);
    }
}

public partial class HudTests
{
    /// <summary>The bar with one skill in slot 3, whose cooldown the test sets.</summary>
    static (UiHost Host, MainPlayerInfoController Bar, ulong Cooldown) SlotBar(Func<float> remain, Func<bool> swapped = null)
    {
        const uint skill = 11000011, buff = 11000081;                           // the striker's swap on its buff (both data sets)
        var m = Model();
        var t = new ServerKeyTable();
        t.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, false, Array.Empty<KeyBinding>(), 0,
            new IReadOnlyList<(int, QuickSlotEntry)>[] { new[] { (3, new QuickSlotEntry((int)skill, 0, 0)) } })));
        m.Keys = new KeyTable(packs, "en"); m.ServerKeys = t; m.Keys.Apply(t);
        var jobs = new JobSystem(m.Tables.Skills);
        jobs.Read(1, 100, new[] { new BookSkill((int)skill, 1, false, true, false) });
        var c = new MainPlayerInfoController
        {
            Send = _ => { },
            SlotWorld = () => new SlotWorld
            {
                Tables = m.Tables.Skills, HasPc = true, Jobs = jobs, Level = 20, Hp = 1000, Sp = 1000, Ep = 1000,
                HasEffect = (id, level, count, compare) => id == buff && swapped != null && swapped(),
                CooldownRemain = (_, _) => remain(), CooldownTotal = _ => (3f, false),
            },
        };
        return (Load(c, m), c, m.Tables.Skills.GetSkillData(skill).CooldownKey);
    }

    [Test, GameData]
    public void ASlotOfTheRowIsFoundWhereItsOwnerPutIt()
    {
        var (h, c, _) = SlotBar(() => 0);
        AsDisplayObject Sprite(int _) => (AsDisplayObject)h.RT.Construct(h.RT.GetClass("flash.display.Sprite"), Array.Empty<object>());
        var row = new NativeSlotRow(MainPlayerInfoController.SlotCount, Sprite);
        c.SetSlotViews(row.Views);
        row.Slots[3].PlaceAt(68, -10, 1.5);
        var place = (AsDisplayObject)c.SlotObject(3);
        Assert.That(place, Is.SameAs(row.Slots[3].Place));
        Assert.That((place.x, place.y, place.scaleX, place.scaleY, place.visible), Is.EqualTo((68.0, -10.0, 1.5, 1.5, true)));
        row.Slots[3].PlaceAt(68, -10, 1.5, false);
        Assert.That(place.visible, Is.False);
    }

    static NativeSlotRow Row() => new(MainPlayerInfoController.SlotCount);

    [Test, GameData]
    public void DrawnSlotsShowWhatTheMoviesSlotsShow([Values] bool touch)
    {
        float remain = 0;
        bool swap = false;
        var (h, c, cooldown) = SlotBar(() => remain, () => swap);
        var movies = c.SlotObject(3);
        string MovieIcon() => Rt.ToString(h.Get(h.Get(movies, "data"), "iconPath"));
        string own = MovieIcon();
        Assert.That(own, Is.Not.Empty);
        var row = Row();
        if (touch) c.SetTouchViews(row.Views); else c.SetSlotViews(row.Views);
        var s = row.Slots[3];
        Assert.That(s.Look.Icon, Is.EqualTo(own), "it shows what it holds at once");
        Assert.That(s.Key, Is.EqualTo(Rt.ToString(h.Get(h.Get(movies, "data"), "shortcutKey"))));
        Assert.That(row.Slots[1].Look.Icon, Is.Null.Or.Empty, "an empty slot");
        Assert.That(c.SlotObject(3), touch ? Is.SameAs(movies) : Is.Null, "the bar's slot is the one that is asked for");

        c.UseSlot(3);
        Assert.That(s.Moves, Is.True, "a click's tween");
        s.Step(1000);
        Assert.That(s.Moves, Is.False);

        float total = (float)h.Model.Tables.Skills.GetSkillData(11000011).GetLevelData(1).Cooldown;
        remain = 3;
        c.OnCooldownStarted(cooldown);
        c.FlushSlotRefresh();
        Assert.That((s.Remain, s.Total), Is.EqualTo((3f, total)), "a skill's whole time is its level's");
        remain = 0;
        c.OnCooldownEnded(cooldown);
        c.FlushSlotRefresh();
        Assert.That(s.Remain, Is.Zero);
        Assert.That(s.ReadyMs, Is.GreaterThanOrEqualTo(0), "the end's light");

        swap = true;
        c.QueueSlotRefresh(0xd);
        c.FlushSlotRefresh();
        Assert.That(s.Element, Is.Not.Null);
        Assert.That(s.Look.Icon, Is.Not.EqualTo(own), "the skill that takes the slot's place");
        if (touch) Assert.That(s.Look.Icon, Is.EqualTo(MovieIcon()));
        swap = false;
        c.QueueSlotRefresh(0xd);
        c.FlushSlotRefresh();
        Assert.That((s.Element, s.Look.Icon), Is.EqualTo(((uint?)null, own)));
        Assert.That(h.RT.Errors, Is.Empty);
    }

    [Test, GameData]
    public void TheMoviesSlotsAreLeftAloneWhileTheEngineDrawsThem()
    {
        var (h, c, _) = SlotBar(() => 0);
        object bar = new(), movies = c.SkillBar;
        Assert.That(c.SlotIconScale(3), Is.EqualTo(1).Within(1e-6));
        Assert.That(c.SlotIconScale(-1), Is.NaN);
        int told = 0;
        var row = Row();
        c.SetSlotViews(row.Views, bar);
        Assert.That(c.SkillBar, Is.SameAs(bar));
        h.Invoked += (_, _, _) => told++;
        c.UseSlot(3);
        row.Step(NativeSlot.TweenMs);
        Assert.That(c.SlotIconScale(3), Is.EqualTo(NativeSlot.TweenLeast).Within(1e-9));
        c.RefreshSlot(MainPlayerInfoController.SlotBag + ".3");
        Assert.That(told, Is.Zero);
        c.SetSlotViews(null);
        Assert.That(c.SkillBar, Is.SameAs(movies), "the movie's bar again");
        c.UseSlot(3);
        Assert.That(told, Is.Not.Zero);
    }
}
