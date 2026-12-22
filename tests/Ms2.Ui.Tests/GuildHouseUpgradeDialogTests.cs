using System.Diagnostics;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIGuildHouseUpgradeDialog (uiguildhouseupgradedialog.cpp) on its movie (needs MS2_DATA): the level tabs, every guild
/// house of the table shown, the upgrade button's text and visibility, and the change theme / upgrade boxes whose yes alone sends.</summary>
[DataFixture]
public class GuildHouseUpgradeDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    static GuildBook Book(List<IOutPacket> sent)
    {
        Setup();
        var b = GuildDialogTests.InGuild();
        b.Send = sent.Add;
        b.FeatureEnabled = id => id == GuildBook.HouseFeature;
        b.LevelByExp = _ => 99;
        b.Info.Fund = int.MaxValue;
        b.Houses = new GuildHouseTable(packs, e => FeatureElements.IsAvailable(packs, e));
        return b;
    }

    static (GuildHouseUpgradeDialogController C, Runtime Rt, List<MessageBoxData> Boxes) Open(GuildBook b, MovieSource from = null)
    {
        var t = tables;
        var boxes = new List<MessageBoxData>();
        var c = new GuildHouseUpgradeDialogController(b)
        {
            CommonByKey = key => t.Common(key) ?? "",
            StringTableText = t.StringTableText,
            PlayerName = () => "Ma",
            ShowBox = boxes.Add,
        };
        var (rt, p) = (from ?? src).Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(t));
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return (c, rt, boxes);
    }

    /// <summary>The open (OnLoadComplete @0x140e39960) on each data set: one tab per house level, the guild's house picked, its
    /// title and facilities shown, no runtime error.</summary>
    [Test, GameData]
    public void TheOpenMakesATabPerLevelAndShowsTheGuildsHouse()
    {
        var b = Book(new List<IOutPacket>());
        var (c, rt, _) = Open(b);
        Assert.That(rt.Errors, Is.Empty);
        var levels = b.Houses.Keys().Select(k => k.Level).Distinct().Count();
        Assert.That(levels, Is.GreaterThan(1), "guildhouse.xml has more than one level");
        Assert.That(c.Themes.Count, Is.EqualTo(levels));
        Assert.That((c.Level, c.Theme), Is.EqualTo((1, 1)));
        var house = b.Houses.Get(1, 1);
        Assert.That(c.FacilityRows.Count, Is.EqualTo((house.Facilities.Count + 1) / 2));
        var title = c.Host.Child("m_themeTitle");
        Assert.That(c.Host.Get(title, "text"), Is.EqualTo(tables.StringTableText(0x36, house.StringKey)));
        Assert.That(Rt.ToBoolean(c.Host.Get(c.Host.Child("m_upgradeButton"), "visible")), Is.False, "the guild's own house: no button");
    }

    /// <summary>The guild's house changes while the dialog is open (CGuildManager::FUN_1413c39e0, guildmanager.cpp:2565 ->
    /// FUN_140e39da0): the picked house is shown again, so its button goes when the guild now has it and comes when it has another. A
    /// closed dialog does not follow.</summary>
    [Test, GameData]
    public void AnUpgradeWhileOpenShowsThePickedHouseAgain()
    {
        var b = Book(new List<IOutPacket>());
        var (c, rt, _) = Open(b);
        var button = c.Host.Child("m_upgradeButton");
        bool Button() { c.Host.Player.Tick(); return Rt.ToBoolean(c.Host.Get(button, "visible")); }
        var next = b.Houses.Keys().First(k => k.Level == 2);
        c.Pick(next.Level, next.Theme);
        Assert.That(Button(), Is.True, "a higher level can be bought");
        b.Apply(new GuildMessage((byte)0x39) { Name = "Ma", HouseLevel = next.Level, HouseTheme = next.Theme });
        Assert.That(Button(), Is.False, "the guild has it now");
        b.Apply(new GuildMessage((byte)0x39) { Name = "Ma", HouseLevel = 1, HouseTheme = 1 });
        Assert.That(Button(), Is.True);
        Assert.That(rt.Errors, Is.Empty);
        c.Close();
        Assert.DoesNotThrow(() => b.Apply(new GuildMessage((byte)0x39) { Name = "Ma", HouseLevel = 1, HouseTheme = 1 }), "closed");
    }

    /// <summary>Every guild house of the table (each level and theme) picked: its theme rows (FUN_140e3a910), its title from string
    /// table 0x36 and its facility names from 0x37 are there, the button shows for a higher level or another theme of the current
    /// level with the matching cost text, and nothing raises a runtime error.</summary>
    [Test, GameData]
    public void EveryHouseOfTheTableShowsWithItsTitleFacilitiesAndButton()
    {
        var b = Book(new List<IOutPacket>());
        var (c, rt, _) = Open(b);
        var button = c.Host.Child("m_upgradeButton");
        var missing = new List<string>();
        int shown = 0;
        foreach (var (level, theme) in b.Houses.Keys())
        {
            c.Pick(level, theme);
            for (int i = 0; i < 2; i++) c.Host.Player.Tick();
            if ((c.Level, c.Theme) != (level, theme)) { missing.Add($"{level}/{theme}: picked {c.Level}/{c.Theme}"); continue; }
            var house = b.Houses.Get(level, theme);
            Assert.That(c.ThemeRows.Count, Is.EqualTo(c.Themes[level].Count), $"{level}/{theme} theme rows");
            if (string.IsNullOrEmpty(tables.StringTableText(0x36, house.StringKey))) missing.Add($"{level}/{theme}: no title {house.StringKey}");
            foreach (var f in house.Facilities)
                if (string.IsNullOrEmpty(tables.StringTableText(0x37, f))) missing.Add($"{level}/{theme}: no facility {f}");
            bool visible = Rt.ToBoolean(c.Host.Get(button, "visible"));
            Assert.That(visible, Is.EqualTo(!(level == 1 && theme == 1)), $"{level}/{theme} button");
            string label = Rt.ToString(c.Host.Get(button, "label"));
            string want = level == 1
                ? Ms2.Quest.ClientFormat.Format(tables.Common("s_guild_ui_house_change_theme"), c.GroupText(house.RethemeCost))
                : Ms2.Quest.ClientFormat.Format(tables.Common("s_guild_ui_house_upgrade_upgrade"), c.GroupText(house.UpgradeCost));
            Assert.That(label, Is.EqualTo(want), $"{level}/{theme} label");
            shown++;
        }
        Assert.That(missing, Is.Empty);
        Assert.That(shown, Is.EqualTo(b.Houses.Count));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>OnUpgradeButtonClicked (@0x140e3abf0): another theme of the current level asks the theme change, the next level
    /// asks the upgrade; no answers nothing, yes sends the theme (0x66) or the upgrade (0x65) with the picked theme; a lower level
    /// does nothing.</summary>
    [Test, GameData]
    public void TheButtonAsksTheThemeChangeOrTheUpgradeAndOnlyYesSends()
    {
        var sent = new List<IOutPacket>();
        var b = Book(sent);
        b.Info.HouseLevel = 2;
        var (c, _, boxes) = Open(b);
        Assert.That(c.Themes[2].Count, Is.GreaterThan(1), "level 2 has more than one theme");
        c.Pick(2, 2);
        c.OnUpgradeButtonClicked();
        c.Pick(3, 1);
        c.OnUpgradeButtonClicked();
        c.Pick(1, 1);
        c.OnUpgradeButtonClicked();
        Assert.That(boxes.Count, Is.EqualTo(2), "a lower level asks nothing");
        foreach (var box in boxes) box.InvokeCallback(1, null);
        Assert.That(sent, Is.Empty);
        foreach (var box in boxes) box.InvokeCallback(0, null);
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new GuildHouseThemeRequest(2), new GuildHouseUpgradeRequest(1) }));
        Assert.That(boxes[0].Msg, Does.Contain(tables.StringTableText(0x36, b.Houses.Get(2, 2).StringKey)));
    }

    /// <summary>Not the master: the button shows but is disabled (SetEnabled(0)); the book refuses the send (common 0x416).</summary>
    [Test, GameData]
    public void AMemberSeesTheButtonDisabled()
    {
        var b = Book(new List<IOutPacket>());
        b.Info.MasterCharId = 99;
        var (c, _, _) = Open(b);
        c.Pick(2, 1);
        var button = c.Host.Child("m_upgradeButton");
        Assert.That(Rt.ToBoolean(c.Host.Get(button, "visible")), Is.True);
        Assert.That(Rt.ToBoolean(c.Host.Get(button, "enabled")), Is.False);
    }

    /// <summary>Every guild npc row's name (string table 0x3f GuildNpcName, the guild dialog's npc upgrade box and rows) and every
    /// house's title (0x36 GuildHouseName) and facility (0x37 stringGuildHouseFacilityName) are in the data.</summary>
    [Test, GameData]
    public void EveryGuildNpcAndHouseStringIsThere()
    {
        Setup();
        var npcs = new GuildNpcTable(packs, e => FeatureElements.IsAvailable(packs, e));
        var houses = new GuildHouseTable(packs, e => FeatureElements.IsAvailable(packs, e));
        Assert.That(npcs.Count, Is.GreaterThan(0));
        var missing = new List<string>();
        foreach (int kind in npcs.Kinds())
            for (int level = 1; npcs.Get(kind, level) is { } n; level++)
                if (string.IsNullOrEmpty(tables.StringTableText(0x3f, n.StringKey))) missing.Add($"npc {kind}/{level}: {n.StringKey}");
        foreach (var (level, theme) in houses.Keys())
        {
            var h = houses.Get(level, theme);
            if (string.IsNullOrEmpty(tables.StringTableText(0x36, h.StringKey))) missing.Add($"house {level}/{theme}: {h.StringKey}");
            foreach (var f in h.Facilities)
                if (string.IsNullOrEmpty(tables.StringTableText(0x37, f))) missing.Add($"house {level}/{theme} facility {f}");
        }
        Assert.That(missing, Is.Empty);
    }

    /// <summary>The open's cost in three cases: the movie's first open (a new movie source: the file read and parse), the first open of
    /// this dialog in a session (the source warm), and a repeat open. Printed for the report; the repeat open is bounded by its allocations.</summary>
    [Test, GameData]
    public void OpenCostThreeCases()
    {
        var b = Book(new List<IOutPacket>());
        var sw = Stopwatch.StartNew();
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        var k = packs;
        Open(b, new MovieSource(n => k.FindByFileName("Resource/Gfx", n + ".gfx") is { } e ? k.Read("Resource/Gfx", e) : null));
        var cold = (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - a0);
        sw.Restart(); a0 = GC.GetAllocatedBytesForCurrentThread();
        Open(b);
        var first = (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - a0);
        sw.Restart(); a0 = GC.GetAllocatedBytesForCurrentThread();
        Open(b);
        var repeat = (sw.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - a0);
        TestContext.Out.WriteLine($"{DataSets.Name} open: cold {cold.Item1:F1} ms {cold.Item2 / 1024} KB, first in session {first.Item1:F1} ms "
            + $"{first.Item2 / 1024} KB, repeat {repeat.Item1:F1} ms {repeat.Item2 / 1024} KB");
        // work, not wall clock: a repeat open reuses the parsed movie, so it allocates a small part of the cold open in this run
        // (a new movie source always reads and parses the file, so its bytes are the steady baseline; the first open in the session
        // is as cheap as a repeat when an earlier test warmed the shared source) and stays under a cap of about three times its measured size (the cold open is 180-195 MB)
        Assert.That(repeat.Item2, Is.LessThan(cold.Item2 / 5), "a repeat open does not redo what the cold open did");
        Assert.That(repeat.Item2, Is.LessThan(20 * 1024 * 1024), "a repeat open measured 6.9 MB");
    }
}
