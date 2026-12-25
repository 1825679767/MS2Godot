using System.Globalization;
using System.Xml.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Guards of the own buff bar's data flags and ring frames (UIProperty::FUN_1401927c0 additionalactionadditional.cpp:1896,
/// AdditionalCliList::AddBuffUI additionalcli_2.cpp:1222, ASEffect::Update aseffect.cpp:118-153, ASEffect::UpdateIcon :236-256,
/// FormatRemain :259-282, ASEffectManager::Layout :491-524, ASTooltip::FUN_1409e2750 astooltip.cpp:4978): the flag parse over
/// both data sets, the strip's show/hide per flag, the 21-icon overflow, the stack text, the 30..149 ring sweep, the end frame,
/// the remain text's units and the tooltip's remain gate.
/// </summary>
[DataFixture]
public partial class BuffBarGuardTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();
    static List<AdditionalLevelData> levels { get => levelsBySet.Value; set => levelsBySet.Value = value; }
    static readonly PerDataSet<List<AdditionalLevelData>> levelsBySet = new();

    static GameTables Tables()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        return tables;
    }

    /// <summary>Every level the client's GetLevel finds by its own number (the lower bound reaches no other).</summary>
    static List<AdditionalLevelData> Levels()
    {
        if (levels != null) return levels;
        var t = Tables().Additional;
        var all = new List<AdditionalLevelData>();
        foreach (var d in t.LoadAll().OrderBy(d => d.Id))
            foreach (var lv in d.Levels)
                if (ReferenceEquals(t.GetLevel(d.Id, lv.Level), lv)) all.Add(lv);
        return levels = all;
    }

    static AdditionalLevelData FromXml(string ui, string basic = "", uint id = 1)
    {
        var parent = new AdditionalData { Id = id };
        return AdditionalLevelData.Load(XElement.Parse($"<level level=\"1\"><Basic {basic}/><UI {ui}/></level>"), parent);
    }

    // ---- the flag parse, per level ----

    [Test]
    public void TheUiFlagsAreParsedAsTheClientReadsThem()
    {
        // iconOnOff: 0 hidden, 1 shown (the default without the attribute), 2 only for one's own cast, 3..12 not in the client's
        // enum and shown (FUN_1401927c0 hides only 0, and 2 for another caster)
        Assert.That(AdditionalLevelData.Load(XElement.Parse("<level level=\"1\"><UI icon=\"a.png\"/></level>"), null).IconOnOff, Is.EqualTo(1), "default");
        Assert.That(AdditionalLevelData.Load(XElement.Parse("<level level=\"1\"/>"), null).ShowIcon(true), Is.False, "no UI element: no icon");
        Assert.That((FromXml("iconOnOff=\"0\" icon=\"a.png\"").ShowIcon(true), FromXml("iconOnOff=\"0\" icon=\"a.png\"").ShowIcon(false)), Is.EqualTo((false, false)), "0");
        Assert.That((FromXml("iconOnOff=\"1\" icon=\"a.png\"").ShowIcon(true), FromXml("iconOnOff=\"1\" icon=\"a.png\"").ShowIcon(false)), Is.EqualTo((true, true)), "1");
        Assert.That((FromXml("iconOnOff=\"2\" icon=\"a.png\"").ShowIcon(true), FromXml("iconOnOff=\"2\" icon=\"a.png\"").ShowIcon(false)), Is.EqualTo((true, false)), "2: own cast only");
        for (int v = 3; v <= 12; v++)
        {
            var lv = FromXml($"iconOnOff=\"{v}\" icon=\"a.png\"");
            Assert.That((lv.IconOnOff, lv.ShowIcon(true), lv.ShowIcon(false)), Is.EqualTo((v, true, true)), "iconOnOff " + v);
        }
        Assert.That(FromXml("iconOnOff=\"1\" icon=\"\"").ShowIcon(true), Is.False, "an empty icon");
        Assert.That(FromXml("iconOnOff=\"1\"").ShowIcon(true), Is.False, "no icon attribute");
        Assert.That(FromXml("iconOnOff=\"2\" icon=\"\"").ShowIcon(true), Is.False, "2 and an empty icon");
    }

    [Test]
    public void TheNoRingFlagsAreKeep99OrHideCooltime()
    {
        // IsHideBuffIcon (additionalactionadditional.cpp:1478): keep condition 99 or isHideCooltime
        Assert.That(FromXml("icon=\"a.png\"", "keepCondition=\"99\"").IsHideBuffIcon, Is.True);
        Assert.That(FromXml("icon=\"a.png\" isHideCooltime=\"1\"", "keepCondition=\"1\"").IsHideBuffIcon, Is.True);
        var plain = FromXml("icon=\"a.png\" isHideCooltime=\"0\"", "keepCondition=\"1\" durationTick=\"5000\"");
        Assert.That((plain.IsHideBuffIcon, plain.IsKeepCondition99, plain.IsHideCooltime, plain.DurationTick), Is.EqualTo((false, false, false, 5000u)));
        Assert.That(FromXml("icon=\"a.png\"").IsHideBuffIcon, Is.False, "no keep condition");
        // a stack cap above 1 only with maxBuffCount; 1 without it
        Assert.That(FromXml("icon=\"a.png\"").MaxBuffCount, Is.EqualTo(1u));
        Assert.That(FromXml("icon=\"a.png\"", "maxBuffCount=\"7\"").MaxBuffCount, Is.EqualTo(7u));
        // the debuff mark of the parent
        Assert.That(new AdditionalLevelData { Parent = new AdditionalData { IsDebuff = true } }.IsBuff, Is.False);
        Assert.That(new AdditionalLevelData { Parent = new AdditionalData() }.IsBuff, Is.True);
    }

    // ---- the strip's add / remove per flag (AddBuffUI) ----

    sealed class Strip : IBuffStrip
    {
        public readonly List<string> Calls = new();
        public void AddBuffEffect(AdditionalBuff buff) => Calls.Add("add " + buff.Key);
        public void UpdateBuffEffect(AdditionalBuff buff) => Calls.Add("update " + buff.Key);
        public void RemoveBuffEffect(int key) => Calls.Add("remove " + key);
        public void QueueSlotRefresh(int flags) { }
    }

    const int Me = 5, Other = 6;

    static BuffPacket Add(int key, uint id, int caster = Me, byte enabled = 1, uint start = 0, uint end = 1000, int overlap = 1) =>
        new(BuffPacket.Add, Me, key, caster, 0, new BuffState(start, end, id, 1, overlap, enabled), 0);

    [Test]
    public void TheStripGetsTheEffectsWhoseIconShowsForTheCaster()
    {
        var s = new Strip();
        var byId = new Dictionary<uint, AdditionalLevelData>
        {
            [1] = FromXml("iconOnOff=\"1\" icon=\"a.png\""),
            [2] = FromXml("iconOnOff=\"0\" icon=\"a.png\""),
            [3] = FromXml("iconOnOff=\"2\" icon=\"a.png\""),
            [4] = FromXml("iconOnOff=\"1\" icon=\"\""),
            [5] = FromXml("iconOnOff=\"7\" icon=\"a.png\""),
        };
        var list = new AdditionalBuffList((id, lv) => byId.GetValueOrDefault(id)) { UpperTargetId = Me, Strip = s };
        int key = 10;
        foreach (var id in byId.Keys)
        {
            list.Apply(Add(key++, id));
            list.Apply(Add(key++, id, Other));
        }
        // 1: both casters; 2: none; 3: own cast only; 4: none; 5: both (key 10 and 11 are id 1, 12 and 13 id 2, ...)
        Assert.That(s.Calls, Is.EqualTo(new[] { "add 10", "add 11", "add 14", "add 18", "add 19" }));
        // a hidden icon is still removed through the strip (RemoveBuffUI has no icon test)
        list.Apply(new BuffPacket(BuffPacket.Remove, Me, 12, Me, 0, null, null));
        Assert.That(s.Calls[^1], Is.EqualTo("remove 12"));
        // UpdateBuffUI asks the same predicate
        s.Calls.Clear();
        foreach (int k in new[] { 10, 12, 14, 15, 16, 18 })
            list.Apply(new BuffPacket(BuffPacket.Modify, Me, k, k % 2 == 0 ? Me : Other, BuffPacket.ModifyState, new BuffState(0, 2000, (uint)((k - 10) / 2 + 1), 1, 1, 1), null));
        // keys 10 (id 1, mine), 14 (id 3, mine), 18 (id 5, mine) update; 12 (id 2) and 16 (id 4) do not; 15 is an id 3 cast by another
        Assert.That(s.Calls, Is.EqualTo(new[] { "update 10", "update 14", "update 18" }));
    }

    // ---- the data sweeps (both sets) ----

    /// <summary>The flag counts of every level the client's table finds, per data set. The first six numbers are the ids and levels
    /// that show for the local player, for another caster, and the levels shown for the local player only; the rest the iconOnOff
    /// values (0 / 1 / 2 / any other), the levels without a ring (keep 99 or isHideCooltime), the levels with a stack cap above 1
    /// and the levels with a duration.</summary>
    [Test]
    [GameData]
    public void TheFlagCountsOfEveryLevelAreTheData()
    {
        var all = Levels();
        var mine = all.Where(l => l.ShowIcon(true)).ToList();
        var other = all.Where(l => l.ShowIcon(false)).ToList();
        var c = new[]
        {
            mine.Select(l => l.Parent.Id).Distinct().Count(), mine.Count,
            other.Select(l => l.Parent.Id).Distinct().Count(), other.Count,
            all.Count(l => l.ShowIcon(true) && !l.ShowIcon(false)),
            all.Count(l => l.IconOnOff == 0), all.Count(l => l.IconOnOff == 1), all.Count(l => l.IconOnOff == 2), all.Count(l => l.IconOnOff > 2 || l.IconOnOff < 0),
            all.Count(l => l.IsHideBuffIcon), all.Count(l => l.MaxBuffCount > 1), all.Count(l => l.DurationTick > 0),
            all.Count(l => l.Icon.Length == 0),
        };
        TestContext.WriteLine($"{DataSets.Name}: levels {all.Count}; flag counts {string.Join(", ", c)}");
        Assert.That(all.Count, Is.GreaterThan(5000));
        bool kr = UiDataRows.IsKr(packs);   // the expectations follow the data read: a GMS2 run points both variables at GMS2
        bool na = UiDataRows.IsNa(packs);
        var want = !kr && !na
            ? new[] { 2522, 5645, 2521, 5643, 2, 1208, 13075, 2, 0, 6356, 743, 8232, 7446 }   // CMS2
            : kr
            ? new[] { 2510, 5640, 2509, 5638, 2, 1220, 13128, 2, 0, 6373, 739, 8272, 7504 }
            : new[] { 2516, 5654, 2516, 5653, 1, 8703, 5797, 1, 10, 6702, 745, 8153, 7526 };
        // the restored data adds four levels that show no icon and no ring (the raw dump has 1220 and 6373 of them)
        if (kr)
        {
            Assert.That(c[5], Is.InRange(want[5], want[5] + 4), "iconOnOff 0 (the raw dump or the restored data): a data update?");
            Assert.That(c[9], Is.InRange(want[9], want[9] + 4), "no ring (the raw dump or the restored data): a data update?");
            c[5] = want[5]; c[9] = want[9];
        }
        // a data update moves these: the message names each count, so check the new or changed levels' flags against the client's
        // parse (FUN_1401927c0, IsHideBuffIcon) before taking the new numbers
        string[] names =
        {
            "own ids", "own levels", "other ids", "other levels", "own-only levels", "iconOnOff 0", "iconOnOff 1", "iconOnOff 2",
            "iconOnOff other", "no ring", "stack cap > 1", "with duration", "empty icon",
        };
        static string Named(string[] n, int[] v) => string.Join(", ", n.Zip(v, (a, x) => $"{a} {x}"));
        Assert.That(Named(names, c), Is.EqualTo(Named(names, want)),
            $"the flag counts of the {(kr ? "kms" : na ? "gms2" : "cms2")} levels changed: a data update? check the changed levels' flags, then update the numbers");
    }

    /// <summary>The effects that show only for the local player (iconOnOff 2) and the ones iconOnOff 3..12 (shown, outside the
    /// client's enum) are the same few ids in both data sets.</summary>
    [Test]
    [GameData]
    public void TheOwnCastOnlyAndTheOutOfEnumLevelsStayWhereTheDataPutsThem()
    {
        var all = Levels();
        bool kr = !UiDataRows.IsNa(packs);   // KMS and CMS2 have the same rows
        var two = all.Where(l => l.IconOnOff == 2).ToList();
        var high = all.Where(l => l.IconOnOff > 2).ToList();
        foreach (var l in two)
        {
            Assert.That(l.ShowIcon(true), Is.EqualTo(l.Icon.Length > 0), $"{l.Parent.Id}/{l.Level} own");
            Assert.That(l.ShowIcon(false), Is.False, $"{l.Parent.Id}/{l.Level} other");
        }
        foreach (var l in high)
        {
            Assert.That(l.ShowIcon(true), Is.EqualTo(l.Icon.Length > 0), $"{l.Parent.Id}/{l.Level} own");
            Assert.That(l.ShowIcon(false), Is.EqualTo(l.Icon.Length > 0), $"{l.Parent.Id}/{l.Level} other");
        }
        TestContext.WriteLine($"{DataSets.Name}: iconOnOff 2 ids {string.Join(",", two.Select(l => l.Parent.Id).Distinct())}; 3+ ids {string.Join(",", high.Select(l => l.Parent.Id).Distinct())} ({high.Count} levels)");
        const string why = " changed: a data update? the ids are in the output; check them against the client's parse, then update the number";
        Assert.That(two.Count, Is.EqualTo(kr ? 2 : 1), $"the {(kr ? "kms" : "gms2")} iconOnOff 2 levels" + why);
        Assert.That(high.Count, Is.EqualTo(kr ? 0 : 10), $"the {(kr ? "kms" : "gms2")} iconOnOff 3+ levels" + why);
    }

    /// <summary>ASTooltip::FUN_1409e2750 (astooltip.cpp:4989): the remain line is added when time is left, the level has a
    /// duration and the icon is not a no-ring one; every showable level.</summary>
    [Test]
    [GameData]
    public void TheTooltipRemainLineFollowsTheDurationAndTheNoRingFlags()
    {
        var t = Tables();
        int open = 0, shut = 0;
        foreach (var l in Levels().Where(l => l.ShowIcon(true)))
        {
            string none = (string)BuffTooltip.Build(t, l, 5, 0)["text"];
            string some = (string)BuffTooltip.Build(t, l, 5, 5000)["text"];
            bool gate = l.DurationTick > 0 && !l.IsHideBuffIcon;
            if (gate)
            {
                Assert.That(some, Does.StartWith(none), $"{l.Parent.Id}/{l.Level}");
                Assert.That(some.Length, Is.GreaterThan(none.Length), $"{l.Parent.Id}/{l.Level}: the remain line");
                Assert.That(some[none.Length..], Does.StartWith("\n\n"), $"{l.Parent.Id}/{l.Level}");
                open++;
            }
            else
            {
                Assert.That(some, Is.EqualTo(none), $"{l.Parent.Id}/{l.Level}: no remain line");
                shut++;
            }
        }
        TestContext.WriteLine($"{DataSets.Name}: remain line on {open} levels, off on {shut}");
        Assert.That(open, Is.GreaterThan(500));
        Assert.That(shut, Is.GreaterThan(500));
    }

    // ---- the own strip on its movie ----

    /// <summary>The own player info's strip over its movie, a buff list that feeds it, and the two clocks (the add / ring clock
    /// and the server tick that RemainTicks reads).</summary>
    sealed class Bar
    {
        public readonly MainPlayerInfoController C = new();
        public readonly AdditionalBuffList List;
        public readonly UiHost H;
        public readonly Player P;
        public readonly Runtime Rt0;
        public readonly AsContainer Buffs, Debuffs;
        public uint Tick, Server = 1000;

        public Bar()
        {
            var t = Tables();
            var m = new UiModel(t) { Keys = new KeyTable(packs, "en"), HasLocalPlayer = true };
            UiFixture.Apply(m);
            List = new AdditionalBuffList(t.Additional.GetLevel) { UpperTargetId = 1, Strip = C, ServerTick = () => Server };
            C.IsUpperTargetId = List.IsUpperTargetId;
            C.OwnBuffs = List;
            C.LocalObjectId = () => 1;
            var (rt, p) = src.Open(C.Movie, r => r.Budget = 20_000_000);
            p.StageW = 1280; p.StageH = 720;
            Rt0 = rt;
            P = p;
            H = new UiHost(p, C, m);
            Assert.That(H.Load(), Is.True);
            C.TickMs = () => Tick;
            var rows = (H.Child("m_effectManager") as AsContainer).Children;
            Buffs = rows[^2] as AsContainer;
            Debuffs = rows[^1] as AsContainer;
        }

        /// <summary>Frames of <paramref name="ms"/> ms each.</summary>
        public void Run(int frames, uint ms = 33)
        {
            for (int i = 0; i < frames; i++) { Tick += ms; C.UpdateEffects(); P.Tick(); }
        }

        public void Add(int key, AdditionalLevelData l, uint start, uint end, int overlap = 1, byte enabled = 1, int caster = 1) =>
            List.Apply(new BuffPacket(BuffPacket.Add, 1, key, caster, 0, new BuffState(start, end, l.Parent.Id, l.Level, overlap, enabled), 0));

        public void Modify(int key, AdditionalLevelData l, uint start, uint end, int overlap, byte enabled) =>
            List.Apply(new BuffPacket(BuffPacket.Modify, 1, key, 1, BuffPacket.ModifyState, new BuffState(start, end, l.Parent.Id, l.Level, overlap, enabled), null));

        public void Remove(int key) => List.Apply(new BuffPacket(BuffPacket.Remove, 1, key, 1, 0, null, null));

        public double Frame(object icon) => Rt.ToNumber(H.Get(H.Get(icon, "m_cooldown"), "currentFrame"));
        public string Text(object icon, string field) => Rt.ToString(H.Get(H.Get(icon, field), "text"));
        public bool Visible(object icon) => ((AsDisplayObject)icon).visible;
        public double X(object icon) => Rt.ToNumber(H.Get(icon, "x"));
        public double Y(object icon) => Rt.ToNumber(H.Get(icon, "y"));
    }

    /// <summary>A level of the data by what it needs: a buff with an icon for the local player, a plain ring (a duration, no
    /// keep 99, no hide), one stack.</summary>
    static AdditionalLevelData Ring(bool debuff = false) =>
        Levels().First(l => l.ShowIcon(true) && l.IsBuff != debuff && l.DurationTick > 0 && !l.IsHideBuffIcon && l.MaxBuffCount == 1
            && l.IconOnOff == 1 && l.Priority == 0);

    [Test]
    [GameData]
    public void TheRingWalksTheAppearFramesThenThe30To149SweepThenTheEnd()
    {
        var l = Ring();
        var b = new Bar();
        const uint total = 10000;
        b.Add(1, l, 1000, 1000 + total);   // the server clock starts at 1000: nothing used yet
        // ASEffect::Update (aseffect.cpp:118-135): the first 500 ms the appear frame elapsed * 60 / 1000. The first update only
        // leaves the clip on its first frame (it is not stopped yet), so the walk starts at the second.
        b.Run(1);
        for (int i = 2; i <= 15; i++)
        {
            b.Run(1);
            uint elapsed = b.Tick;
            if (elapsed >= 500) break;
            Assert.That(b.Frame(b.Buffs.Children[0]), Is.EqualTo(elapsed * 60 / 1000), $"appear at {elapsed} ms");
        }
        Assert.That(b.Tick, Is.GreaterThan(400u));
        // after 500 ms: 30 + 120 * used / total, the used part of the span (the server tick), 30 at the start, 149 at the end
        var ring = b.Buffs.Children[0];
        foreach (var (server, want) in new (uint, int)[] { (1000, 30), (4333, 69), (6001, 90), (9999, 137), (10999, 149), (11000, 0x95) })
        {
            b.Server = server;
            b.Run(1, 100);
            if (server == 11000)
            {
                Assert.That(b.Frame(ring), Is.EqualTo(0x95), "the end frame");
                Assert.That(b.Text(ring, "m_textField"), Is.EqualTo(""), "no remain text at the end");
                Assert.That(b.Visible(ring), Is.False, "the expired icon is hidden by the next layout");
            }
            else
            {
                int expect = (int)(30.0 + 120.0 * (server - 1000) / total);
                Assert.That(expect, Is.EqualTo(want), $"the table's own value at {server}");
                Assert.That(b.Frame(ring), Is.EqualTo(want), $"ring at server tick {server}");
                Assert.That(b.Visible(ring), Is.True);
            }
        }
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ANoRingLevelAndAnEmptySpanHoldFrame30AndShowNoText()
    {
        var t = Tables();
        var keep99 = Levels().First(l => l.ShowIcon(true) && l.IsKeepCondition99 && l.IsBuff);
        var hideCooltime = Levels().First(l => l.ShowIcon(true) && l.IsHideCooltime && !l.IsKeepCondition99 && l.IsBuff);
        var ring = Ring();
        var b = new Bar();
        b.Add(1, keep99, 1000, 11000);
        b.Add(2, hideCooltime, 1000, 11000);
        b.Add(3, ring, 5000, 5000);          // start == end: no span
        b.Run(30);
        b.Server = 6000;
        b.Run(5, 120);
        Assert.That(b.Buffs.Children, Has.Count.EqualTo(3));
        foreach (var icon in b.Buffs.Children)
        {
            Assert.That(b.Frame(icon), Is.EqualTo(0x1e));
            Assert.That(b.Text(icon, "m_textField"), Is.EqualTo(""));
            Assert.That(b.Visible(icon), Is.True);
        }
        // past its end a no-ring effect stays (the client never expires one; the server removes it)
        b.Server = 90000;
        b.Run(5, 120);
        foreach (var icon in b.Buffs.Children) Assert.That((b.Frame(icon), b.Visible(icon)), Is.EqualTo((0x1e, true)));
        Assert.That(b.Rt0.Errors, Is.Empty);
        Assert.That(t.Additional.GetLevel(keep99.Parent.Id, keep99.Level), Is.SameAs(keep99));
    }

    [Test]
    [GameData]
    public void ADisabledKeep99EffectHasNoIconUntilItIsEnabled()
    {
        // IsActive (additionalcli_1.cpp:614-623): a keep condition 99 record needs its enabled flag; ASEffect's m_e8, the layout's !IsTimed
        var keep99 = Levels().First(l => l.ShowIcon(true) && l.IsKeepCondition99 && l.IsBuff);
        var b = new Bar();
        b.Add(1, keep99, 0, 0, enabled: 0);
        b.Run(30);
        var icon = b.Buffs.Children[0];
        Assert.That(b.Visible(icon), Is.False, "disabled");
        b.Modify(1, keep99, 0, 0, 1, 1);
        b.Run(30);
        Assert.That((b.Visible(icon), b.Frame(icon)), Is.EqualTo((true, 0x1e)), "enabled");
        b.Modify(1, keep99, 0, 0, 1, 0);
        b.Run(30);
        Assert.That(b.Visible(icon), Is.False, "disabled again");
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheStripShows21IconsInSevenColumnsGoingUpAndHidesTheRest()
    {
        // the own manager: Max 0x15, Columns 7, rows up, 42 px apart (uimainplayerinfo.cpp:487-493, aseffect.cpp:491-524)
        var l = Ring();
        var b = new Bar();
        for (int i = 0; i < 23; i++) b.Add(100 + i, l, 1000, 1000 + 60000);
        b.Run(30);
        var icons = b.Buffs.Children;
        Assert.That(icons, Has.Count.EqualTo(23));
        for (int i = 0; i < 23; i++)
        {
            var icon = icons[i];
            Assert.That(b.Visible(icon), Is.EqualTo(i < 21), $"icon {i}");
            if (i < 21)
                Assert.That((b.X(icon), b.Y(icon)), Is.EqualTo(((i % 7) * 42.0, -(i / 7) * 42.0)), $"icon {i} position");
        }
        // an expired effect gives its slot to the next one: no scroll or page, the first 21 timed effects are shown
        b.Remove(100);
        b.Run(2);
        Assert.That(icons.Count(i => b.Visible(i)), Is.EqualTo(21));
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AnExpiredEffectGivesItsSlotToTheNextOne()
    {
        var l = Ring();
        var b = new Bar();
        for (int i = 0; i < 22; i++) b.Add(100 + i, l, 1000, i == 0 ? 3000u : 61000u);
        b.Run(30);
        var icons = b.Buffs.Children;
        Assert.That(icons.Count(i => b.Visible(i)), Is.EqualTo(21));
        Assert.That(b.Visible(icons[21]), Is.False, "the 22nd");
        b.Server = 4000;      // the first one ends
        b.Run(3, 120);
        Assert.That(b.Visible(icons[0]), Is.False, "expired");
        Assert.That(icons.Count(i => b.Visible(i)), Is.EqualTo(21));
        Assert.That(b.Visible(icons[21]), Is.True, "the 22nd takes the slot");
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheStackTextShowsOnlyAboveOne()
    {
        // UpdateIcon (aseffect.cpp:249-252): the overlap count when above 1, else empty; a modify refreshes it
        var l = Levels().First(x => x.ShowIcon(true) && x.IsBuff && x.MaxBuffCount > 1 && x.DurationTick > 0 && !x.IsHideBuffIcon && x.IconOnOff == 1);
        var b = new Bar();
        b.Add(1, l, 1000, 61000, overlap: 3);
        b.Add(2, l, 1000, 61000, overlap: 1);
        b.Run(30);
        var (three, one) = (b.Buffs.Children[0], b.Buffs.Children[1]);
        Assert.That((b.Text(three, "m_textCountField"), b.Text(one, "m_textCountField")), Is.EqualTo(("3", "")));
        b.Modify(2, l, 1000, 61000, 5, 1);
        b.Modify(1, l, 1000, 61000, 1, 1);
        b.Run(30);
        Assert.That((b.Text(three, "m_textCountField"), b.Text(one, "m_textCountField")), Is.EqualTo(("", "5")));
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheRemainTextUsesCompactAccurateUnitsAndTenthsUnderFiveSeconds()
    {
        // Compact accurate FormatRemainText (improving on retail FormatRemain @0x1409b3d50):
        // 1-letter units ("59m", "23h", "1d") so 32 px icons never clip "59min" -> "59mi",
        // "m:ss" for 1-9 min ("1:59" instead of truncated "1min"), tenths under 5.0 s ("4.9s", "0.4s").
        var l = Ring();
        var b = new Bar();
        b.Add(1, l, 1000, 1000 + 400000 * 1000u);
        b.Run(30);
        var icon = b.Buffs.Children[0];
        foreach (var (remainMs, want) in new (uint, string)[]
        {
            (200000_000, "2d"), (86400_000, "1d"), (86399_000, "23h"),
            (3600_000, "1h"), (3599_000, "59m"), (600_000, "10m"),
            (599_000, "9:59"), (119_000, "1:59"), (90_000, "1:30"), (60_000, "1:00"),
            (59_000, "59s"), (5_100, "5s"), (5_000, "5s"),
            (4_900, "4.9s"), (1_500, "1.5s"), (400, "0.4s"), (50, "0.1s"),
        })
        {
            b.Server = 1000 + 400000_000 - remainMs;
            b.Run(2, 120);
            Assert.That(b.Text(icon, "m_textField"), Is.EqualTo(want), $"remain {remainMs} ms");
        }
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ImmediateTimerShowsOnFrameOneWithoutWaiting500Ms()
    {
        // Default-on improvement over ASEffect::Update (aseffect.cpp:124-130): timer text shows on frame 1
        // (elapsed = 0 ms) instead of staying blank for the first 500 ms appear animation.
        var l = Ring();
        var b = new Bar();
        b.Add(1, l, 1000, 1000 + 119_000);
        b.C.UpdateEffects();   // elapsed = 0 ms!
        b.P.Tick();
        var icon = b.Buffs.Children[0];
        Assert.That(b.Text(icon, "m_textField"), Is.EqualTo("1:59"), "timer text shows immediately at elapsed = 0 ms");
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void OverflowBadgeShowsHiddenCountPast21AndHidesWhenCountDrops()
    {
        var l = Ring();
        var b = new Bar();
        for (int i = 0; i < 23; i++) b.Add(100 + i, l, 1000, 61000);
        b.Run(5);
        Assert.That(b.C.Effects.BuffOverflow, Is.EqualTo(2));
        Assert.That(b.C.Effects.BuffOverflowBadge, Is.Not.Null);
        Assert.That(b.C.Effects.BuffOverflowBadge.visible, Is.True);
        Assert.That(b.C.Effects.BuffOverflowBadge.Text, Is.EqualTo("+2"));

        b.Remove(100);
        b.Run(2);
        Assert.That(b.C.Effects.BuffOverflow, Is.EqualTo(1));
        Assert.That(b.C.Effects.BuffOverflowBadge.Text, Is.EqualTo("+1"));

        b.Remove(101);
        b.Run(2);
        Assert.That(b.C.Effects.BuffOverflow, Is.EqualTo(0));
        Assert.That(b.C.Effects.BuffOverflowBadge.visible, Is.False);
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void OverflowBadgeUsesRenderedPillGraphicsAndClearHidesItImmediately()
    {
        var l = Ring();
        var b = new Bar();
        for (int i = 0; i < 23; i++) b.Add(100 + i, l, 1000, 61000);
        b.Run(5);
        Assert.That(b.C.Effects.BuffOverflow, Is.EqualTo(2));
        Assert.That(b.C.Effects.BuffOverflowBadge, Is.Not.Null);
        Assert.That(b.C.Effects.BuffOverflowBadge.visible, Is.True);

        // Badge sits inside a sprite pill whose Flash graphics (rendered by As3View's GraphicsNode) draw the pill fill + border.
        var pill = b.C.Effects.BuffOverflowBadge.Parent as AsSprite;
        Assert.That(pill, Is.Not.Null, "overflow badge parent is a pill AsSprite");
        Assert.That(pill.GraphicsOrNull?.HasDrawing, Is.True, "overflow pill draws its background and border via Graphics");
        var mesh = pill.GraphicsOrNull.Drawing.Mesh();
        Assert.That(mesh.Parts.Any(p => !p.Stroke && p.Drawn), Is.True, "pill has a filled background");
        Assert.That(mesh.Parts.Any(p => p.Stroke && p.Drawn), Is.True, "pill has a stroked border");
        Assert.That(pill.visible, Is.True);

        // Clear() must hide the pill/badge and reset overflow counts immediately without needing another Update().
        b.C.Effects.Clear();
        Assert.That(b.C.Effects.BuffOverflow, Is.EqualTo(0), "Clear resets BuffOverflow synchronously");
        Assert.That(b.C.Effects.BuffOverflowBadge.visible, Is.False, "Clear hides badge synchronously");
        Assert.That(pill.visible, Is.False, "Clear hides pill synchronously");
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    public void FormatRemainTextAllocatesNothingUnderTwentyFourHours()
    {
        // Warm up caches
        _ = BuffEffect.FormatRemainText(119f);
        _ = BuffEffect.FormatRemainText(599f);
        _ = BuffEffect.FormatRemainText(4.9f);
        _ = BuffEffect.FormatRemainText(59f);
        _ = BuffEffect.FormatRemainText(3600f);

        long bytes = Alloc.Least(() =>
        {
            for (int s = 1; s < 600; s++) _ = BuffEffect.FormatRemainText(s);
            for (int t = 1; t < 50; t++) _ = BuffEffect.FormatRemainText(t * 0.1f);
            for (int h = 1; h < 24; h++) _ = BuffEffect.FormatRemainText(h * 3600f);
        });
        Assert.That(bytes, Is.EqualTo(0), "formatting all durations under 24h allocates 0 bytes");
    }

    [Test]
    [GameData]
    public void ReAddingSameKeyDetachesOldClipWithoutLeakingOrphans()
    {
        // Default-on fix for ASEffectManager::AddEffect (aseffect.cpp:424) key-overwrite orphan leak.
        var l = Ring();
        var b = new Bar();
        b.Add(7, l, 1000, 61000);
        b.Run(3);
        Assert.That(b.Buffs.Children, Has.Count.EqualTo(1));
        var first = b.Buffs.Children[0];

        // Re-add the exact same key directly on the manager (key overwrite)
        b.C.Effects.AddEffect(b.List.Buffs.First(x => x.Key == 7));
        b.Run(3);
        Assert.That(b.Buffs.Children, Has.Count.EqualTo(1), "old clip detached instead of orphaned in ContainerA");
        Assert.That(b.Buffs.Children[0], Is.Not.SameAs(first), "replaced with new clip");
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void OptionalExpiringPulsePulsesAlphaUnderThreeSecondsAndRestoresWhenOff()
    {
        var l = Ring();
        var b = new Bar();
        b.Add(1, l, 1000, 11000);
        b.Server = 9500;       // 1.5 s remaining (< 3.0 s)
        b.Run(20);
        var icon = (AsDisplayObject)b.Buffs.Children[0];

        // Default Off: alpha stays 1.0
        Assert.That(b.C.ExpiringPulse, Is.False);
        Assert.That(icon.alpha, Is.EqualTo(1.0).Within(1e-6));

        // Turn On: alpha pulses below 1.0 across the < 3 s window
        b.C.SetExpiringPulse(true);
        double minAlpha = 1.0;
        for (uint ms = 9000; ms < 10900; ms += 50)
        {
            b.Server = ms;
            b.Run(1, 50);
            if (icon.alpha < minAlpha) minAlpha = icon.alpha;
        }
        Assert.That(minAlpha, Is.LessThan(0.7), "expiring icon visibly pulses below 1.0 alpha");

        // Turn Off live: alpha immediately restores to 1.0
        b.C.SetExpiringPulse(false);
        Assert.That(icon.alpha, Is.EqualTo(1.0).Within(1e-6));
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void RaidDebuffClassifierRecognizesSharedDebuffsAndFiltersPersonalDotsOnRealData()
    {
        var t = Tables();
        var list = new AdditionalBuffList(t.Additional.GetLevel);
        int nextKey = 1;
        AdditionalBuff Make(uint id, int caster, int owner, ushort level = 1)
        {
            var lv = t.Additional.GetLevel(id, level);
            Assert.That(lv, Is.Not.Null, $"{DataSets.Name}: effect {id} lv {level} missing");
            int key = nextKey++;
            list.Apply(new BuffPacket(BuffPacket.Add, owner, key, caster, 0, new BuffState(0, 60000, id, level, 1, 1), 0));
            return list.Buffs.First(x => x.Key == key);
        }
        // Other player (caster 2) on boss (owner 100)
        // Shield Toss (10100071), Smiting Aura (10400122), Decay (10800283, SA 171 defensive_damageV), Static Flash (11100131)
        foreach (uint raidId in new uint[] { 10100071, 10400122, 10800283, 11100131 })
            Assert.That(BuffEffect.IsRaidOrSharedDebuff(Make(raidId, caster: 2, owner: 100), id => id == 2), Is.True, $"raid debuff {raidId}");
        // CC debuffs (ConfusionMove, SkillUseDisable) on real data are also kept
        var confuse = Levels().First(l => l.ShowIcon(true) && !l.IsBuff && l.ConfusionMove != 0 && l.Parent != null);
        Assert.That(BuffEffect.IsRaidOrSharedDebuff(Make(confuse.Parent.Id, caster: 2, owner: 100, confuse.Level), id => id == 2), Is.True, $"ConfusionMove debuff {confuse.Parent.Id}");
        var silence = Levels().First(l => l.ShowIcon(true) && !l.IsBuff && l.SkillUseDisable != 0 && l.Parent != null);
        Assert.That(BuffEffect.IsRaidOrSharedDebuff(Make(silence.Parent.Id, caster: 2, owner: 100, silence.Level), id => id == 2), Is.True, $"SkillUseDisable debuff {silence.Parent.Id}");
        // Redoubled Pain (10800171), Toxic Powder (40005011): other player's personal DoTs (filtered out)
        foreach (uint dotId in new uint[] { 10800171, 40005011 })
            Assert.That(BuffEffect.IsRaidOrSharedDebuff(Make(dotId, caster: 2, owner: 100), id => id == 2), Is.False, $"personal DoT {dotId}");
        // Same personal DoT cast by the boss itself (caster == owner) counts as a boss mechanic -> kept
        Assert.That(BuffEffect.IsRaidOrSharedDebuff(Make(40005011, caster: 100, owner: 100), id => id == 2), Is.True, "boss self-cast mechanic kept");

        // Whole-table census of visible debuffs on this dataset (first visible level of each unique additional effect)
        bool gms2 = DataSets.Name == "gms2";
        int totalVisibleDebuffs = 0, raidKept = 0, personalFiltered = 0, sa171Kept = 0, confuseKept = 0, silenceKept = 0;
        var seen = new HashSet<uint>();
        foreach (var lv in Levels())
        {
            if (lv.Parent == null || !lv.ShowIcon(true) || lv.IsBuff || !seen.Add(lv.Parent.Id)) continue;
            totalVisibleDebuffs++;
            var b = Make(lv.Parent.Id, caster: 2, owner: 100, lv.Level);
            bool kept = BuffEffect.IsRaidOrSharedDebuff(b, id => id == 2);
            if (kept) raidKept++; else personalFiltered++;
            // defensive_damageV: 171 of the KMS table, 238 of the GMS2 rows (171, 175 and 176 are other abilities there)
            if (gms2) Assert.That(new[] { 171, 175, 176 }.Any(x => lv.SpecialAbilities?.ContainsKey(x) == true), Is.False, $"debuff {lv.Parent.Id}");
            if (lv.SpecialAbilities?.ContainsKey(gms2 ? 238 : 171) == true)
            {
                Assert.That(kept, Is.True, $"defensive_damageV (171) debuff {lv.Parent.Id} must be kept");
                sa171Kept++;
            }
            if (lv.ConfusionMove != 0)
            {
                Assert.That(kept, Is.True, $"ConfusionMove debuff {lv.Parent.Id} must be kept");
                confuseKept++;
            }
            if (lv.SkillUseDisable != 0)
            {
                Assert.That(kept, Is.True, $"SkillUseDisable debuff {lv.Parent.Id} must be kept");
                silenceKept++;
            }
        }
        Assert.That(sa171Kept, Is.GreaterThan(0), "dataset contains defensive_damageV (171) debuffs");
        TestContext.WriteLine($"{DataSets.Name} debuff census: total={totalVisibleDebuffs}, raidKept={raidKept}, personalFiltered={personalFiltered}, sa171={sa171Kept}, confuse={confuseKept}, silence={silenceKept}");
    }

    [Test]
    [GameData]
    public void TheOwnStripsFrameWalkAllocatesNothingOnceItsEffectsSettled()
    {
        // ASEffectManager::Update (@0x1409b5610) runs every frame for the own strip (MainPlayerInfoController.UpdateEffects):
        // six effects attached and ended (nothing timed), 200 frames
        var ring = Ring();
        var b = new Bar();
        for (int k = 1; k <= 6; k++) b.Add(k, ring, 1000, 2000);
        b.Server = 9000;
        b.Run(30);                              // attached, past their end: every effect ended
        Assert.That(b.Buffs.Children.Count(i => b.Visible(i)), Is.EqualTo(0), "all ended");
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 200; i++) b.C.UpdateEffects(); }), Is.LessThan(512), "200 frames of 6 ended effects");
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheOwnStripsFrameAllocatesNothingForEffectsWithoutARing()
    {
        // a keep-99 effect stays timed with frame 0x1e held and no remain text (ASEffect::Update aseffect.cpp:131-135): 200 frames
        var keep99 = Levels().First(l => l.ShowIcon(true) && l.IsKeepCondition99 && l.IsBuff);
        var b = new Bar();
        for (int k = 11; k <= 16; k++) b.Add(k, keep99, 0, 0);
        b.Run(30);
        Assert.That(b.Buffs.Children.Count(i => b.Visible(i)), Is.EqualTo(6), "the keep-99 effects show");
        Assert.That(Alloc.Least(() => { for (int i = 0; i < 200; i++) b.C.UpdateEffects(); }), Is.LessThan(512), "200 frames of 6 no-ring effects");
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    // ---- the held ring frame: only GotoFrame moves the clip (BuffEffect remembers the frame it stopped the clip on) ----

    static AsMovieClip RingClip(Bar b, object icon) => (AsMovieClip)b.H.Get(icon, "m_cooldown");

    [Test]
    [GameData]
    public void EveryRingFrameHoldsOnceStoppedWithoutAnUpdate()
    {
        // the movie itself: no frame script of m_cooldown's timeline plays it on or moves it, and the player's ticks do not
        var b = new Bar();
        b.Add(1, Ring(), 1000, 11000);
        b.Run(20);
        var clip = RingClip(b, b.Buffs.Children[0]);
        TestContext.WriteLine($"{DataSets.Name}: m_cooldown {clip.totalFrames} frames, frame scripts at {string.Join(",", clip.FrameScripts.Keys.Order())}");
        Assert.That(clip.totalFrames, Is.GreaterThanOrEqualTo(0x95), "the strip's end frame is on the timeline");
        for (int f = 1; f <= 0x95; f++)
        {
            b.H.Invoke(clip, "gotoAndStop", f);
            for (int i = 0; i < 3; i++) b.P.Tick();
            Assert.That((clip.currentFrame, clip.isPlaying), Is.EqualTo((f, false)), $"frame {f} after three player ticks");
        }
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AHeldNoRingFrameSurvivesARefreshAndARelayout()
    {
        // a reset: a modify (SetBuff) runs UpdateIcon again (the border's gotoAndStop, the texts, the movie's setIcon) on an
        // effect whose ring frame is remembered; a relayout: the 21-icon cap hides and shows the held icons
        var keep99 = Levels().First(l => l.ShowIcon(true) && l.IsKeepCondition99 && l.IsBuff);
        var b = new Bar();
        for (int k = 1; k <= 23; k++) b.Add(k, keep99, 0, 0);
        b.Run(30);
        var icons = b.Buffs.Children.ToList();
        Assert.That(icons.Count(i => b.Visible(i)), Is.EqualTo(21));
        Assert.That(icons.Select(i => b.Frame(i)), Is.All.EqualTo(0x1e), "held after the appear");
        for (int k = 1; k <= 23; k++) b.Modify(k, keep99, 0, 0, 2, 1);
        b.Run(3);
        Assert.That(icons.Select(i => b.Text(i, "m_textCountField")), Is.All.EqualTo("2"), "the refresh ran");
        Assert.That(icons.Select(i => b.Frame(i)), Is.All.EqualTo(0x1e), "held through setIcon");
        b.Remove(1);
        b.Remove(2);
        b.Run(3);
        Assert.That(icons.Skip(2).Select(i => b.Visible(i)), Is.All.True, "the two hidden icons are shown");
        Assert.That(icons.Skip(2).Select(i => b.Frame(i)), Is.All.EqualTo(0x1e), "held through the relayout");
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ARefreshedRingAndAReAddedKeyMoveTheClipAgain()
    {
        // a ring refreshed to a new span leaves the remembered frame for the new one; a key added again (AddEffect's SetAt, or a
        // remove and an add) gets a new effect and a new clip (no pool: BindChildren constructs one per effect), which walks the
        // appear frames from its own start
        var l = Ring();
        var b = new Bar();
        b.Add(1, l, 1000, 11000);
        b.Run(20);
        var icon = b.Buffs.Children[0];
        b.Server = 7000;
        b.Run(2, 100);
        Assert.That(b.Frame(icon), Is.EqualTo(102), "30 + 120 * 6000 / 10000");
        b.Modify(1, l, 7000, 17000, 1, 1);
        b.Run(2, 100);
        Assert.That(b.Frame(icon), Is.EqualTo(30), "the new span starts the ring again");
        b.Remove(1);
        b.Add(1, l, 7000, 17000);
        b.Run(1);
        b.Run(3);
        var again = b.Buffs.Children[^1];
        Assert.That(again, Is.Not.SameAs(icon), "a new clip");
        Assert.That(b.Frame(again), Is.LessThan(30), "the new clip's appear frames");
        b.Run(20);
        Assert.That(b.Frame(again), Is.EqualTo(30));
        Assert.That(b.Rt0.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void ACountingRingSetsItsRemainTextOnlyWhenTheTextChanges()
    {
        // ASEffect::Update (aseffect.cpp:136-145) formats the remain text every 100 ms; the strip sets it only when the shown text
        // (whole minutes here) changes. Six rings with about 31 minutes left, 200 frames of 33 ms with both clocks running:
        // neither the text nor the ring frame changes
        var ring = Ring();
        var b = new Bar();
        for (int k = 1; k <= 6; k++) b.Add(k, ring, 1000, 1000 + 3600_000);
        b.Server = 1000 + 1700_000;
        b.Run(30);
        Assert.That(b.Buffs.Children.Select(i => b.Text(i, "m_textField")), Is.All.EqualTo("31m"));
        long bytes = Alloc.Least(() => { for (int i = 0; i < 200; i++) { b.Tick += 33; b.Server += 33; b.C.UpdateEffects(); } });
        Assert.That(bytes, Is.LessThan(512), "200 frames of 6 counting rings whose text stays");
        Assert.That(b.Buffs.Children.Select(i => b.Text(i, "m_textField")), Is.All.EqualTo("31m"));
        // the text still follows the time: a minute less, then seconds, then a refresh that clears it and sets it again
        b.Server = 1000 + 3600_000 - 1799_000;
        b.Run(2, 120);
        Assert.That(b.Text(b.Buffs.Children[0], "m_textField"), Is.EqualTo("29m"));
        b.Server = 1000 + 3600_000 - 59_000;
        b.Run(2, 120);
        Assert.That(b.Text(b.Buffs.Children[0], "m_textField"), Is.EqualTo("59s"));
        b.Modify(1, ring, 1000, 1000 + 3600_000, 2, 1);
        b.Run(2, 120);
        Assert.That(b.Text(b.Buffs.Children[0], "m_textField"), Is.EqualTo("59s"), "UpdateIcon's empty text is set again");
        Assert.That(b.Rt0.Errors, Is.Empty);
    }
}
