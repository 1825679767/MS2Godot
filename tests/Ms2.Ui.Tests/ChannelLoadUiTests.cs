using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Server extension ChannelLoad in the in-game channel lists (docs/server-extensions.md): the dropdown label gets quiet / normal / busy
/// when the server sent a load, and both lists read as the original client's without one.
/// </summary>
[DataFixture]
[NonParallelizable]
public class ChannelLoadUiTests
{
    [Test]
    public void TheWordFollowsTheThresholds()
    {
        Assert.That(ChannelLoadLabel.Word(0), Is.EqualTo(ChannelLoadLabel.Quiet));
        Assert.That(ChannelLoadLabel.Word(33), Is.EqualTo(ChannelLoadLabel.Quiet));
        Assert.That(ChannelLoadLabel.Word(34), Is.EqualTo(ChannelLoadLabel.Normal));
        Assert.That(ChannelLoadLabel.Word(66), Is.EqualTo(ChannelLoadLabel.Normal));
        Assert.That(ChannelLoadLabel.Word(67), Is.EqualTo(ChannelLoadLabel.Busy));
        Assert.That(ChannelLoadLabel.Word(100), Is.EqualTo(ChannelLoadLabel.Busy));
        Assert.That(ChannelLoadLabel.Decorate("CH 1", 80), Is.EqualTo("CH 1 (Busy)"));
        Assert.That(ChannelLoadLabel.Decorate("CH 1", null), Is.EqualTo("CH 1"));
    }

    [Test]
    public void TheStoreIsEmptyUntilALoadComes()
    {
        var loads = new ChannelLoads();
        Assert.That(loads.IsEmpty);
        Assert.That(loads.Percent(1), Is.Null);
        loads.Set(new Dictionary<int, int> { [1] = 20 });
        Assert.That(loads.Percent(1), Is.EqualTo(20));
        Assert.That(loads.Percent(2), Is.Null, "a channel the answer leaves out keeps its label");
        loads.Clear();
        Assert.That(loads.Percent(1), Is.Null);
    }

    static (string[] Label, string[] Dropdown) Rows(object[] args)
    {
        var rows = (AsArray)args[0];
        var label = new string[rows.Length];
        var dropdown = new string[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            var row = (AsObject)rows.Items[i];
            label[i] = Rt.ToString(row.GetDynamic("label"));
            dropdown[i] = Rt.ToString(row.GetDynamic("labelDropdown"));
        }
        return (label, dropdown);
    }

    [Test]
    [GameData]
    public void TheSystemMenuAndMinimapListsShowTheLoadOnlyWhenSent()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        string lang = packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en";
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, lang);
        string ch = tables.Common("s_word_ch") ?? "CH";
        Func<int, int?> load = c => c == 1 ? 90 : c == 2 ? 10 : null;

        foreach (bool withLoad in new[] { false, true })
        {
            var menu = new SystemMenuController
            {
                MapType = 0,
                ChannelWord = ch,
                CurrentChannel = 2,
                Channels = new[] { new ChannelRow(1), new ChannelRow(2), new ChannelRow(3) },
            };
            if (withLoad) menu.ChannelLoad = load;
            var (rtMenu, pMenu) = src.Open(menu.Movie, r => r.Budget = 20_000_000);
            pMenu.StageW = 1280; pMenu.StageH = 720;
            var hMenu = new UiHost(pMenu, menu, new UiModel(tables));
            object[] menuRows = null;
            hMenu.Invoked += (_, method, a) => { if (method == "buildChannelList") menuRows = a; };
            Assert.That(hMenu.Load(), Is.True, "sysmenu: " + string.Join("; ", rtMenu.Errors));
            for (int i = 0; i < 10; i++) pMenu.Tick();
            menu.Notify();
            Assert.That(menuRows, Is.Not.Null, "the menu builds its channel list");
            var (mLabel, mDrop) = Rows(menuRows);
            Assert.That(mDrop, Is.EqualTo(withLoad
                ? new[] { $"{ch} 1 (Busy)", $"{ch} 2 (Quiet)", $"{ch} 3" }
                : new[] { $"{ch} 1", $"{ch} 2", $"{ch} 3" }));
            // the system menu movie's buildChannelList sets label = group prefix + " " + labelDropdown (no group: one space)
            Assert.That(mLabel, Is.EqualTo(mDrop.Select(d => " " + d).ToArray()));
            Assert.That(rtMenu.Errors, Is.Empty);

            var mmModel = new UiModel(tables);
            mmModel.Field.Name = "Tria";
            mmModel.Field.MapId = 2000001;
            mmModel.Field.Channel = 2;
            mmModel.Field.Channels = new[] { 1, 2, 3 };
            var mm = new MinimapController();
            if (withLoad) mm.ChannelLoad = load;
            var (rtMm, pMm) = src.Open(mm.Movie, r => r.Budget = 25_000_000);
            pMm.StageW = 1280; pMm.StageH = 720;
            var hMm = new UiHost(pMm, mm, mmModel);
            object[] mmRows = null;
            hMm.Invoked += (_, method, a) => { if (method == "buildChannelList") mmRows = a; };
            Assert.That(hMm.Load(), Is.True, "minimap: " + string.Join("; ", rtMm.Errors));
            for (int i = 0; i < 6; i++) pMm.Tick();
            mm.Notify();
            Assert.That(mmRows, Is.Not.Null, "the minimap builds its channel list");
            var (_, mmDrop) = Rows(mmRows);   // the minimap movie also puts the group prefix and a space before both labels
            Assert.That(mmDrop[0].TrimStart(), Is.EqualTo(withLoad ? $"{ch} 1 (Busy)" : $"{ch} 1"));
            Assert.That(mmDrop[2].TrimStart(), Is.EqualTo($"{ch} 3"));
            Assert.That(rtMm.Errors, Is.Empty);
        }
    }

    // Opening the minimap's channel list asks for the load (m_channel's "select" with selected true); the answer rebuilds the
    // list with the words and keeps it open, without asking again. A DynamicChannel rebuild closes it as the client's does.
    [Test]
    [GameData]
    public void OpeningTheMinimapChannelListAsksForTheLoadAndTheAnswerKeepsItOpen()
    {
        var dir = DataSets.Dir();
        using var packs = new PackSet(dir);
        string lang = packs.Exists("Xml", "string/kr/stringcommon.xml") ? "kr" : "en";
        var src = TestData.Movies(packs);
        var tables = GameTables.Shared(packs, lang);
        var model = new UiModel(tables);
        model.Field.Name = "Tria";
        model.Field.MapId = 2000001;
        model.Field.Channel = 2;
        model.Field.Channels = new[] { 1, 2, 3 };
        int? load1 = null;
        int asks = 0;
        var mm = new MinimapController { ChannelLoad = c => c == 1 ? load1 : null };
        mm.ChannelListOpened = () => asks++;
        var (rt, p) = src.Open(mm.Movie, r => r.Budget = 25_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, mm, model);
        object[] rows = null;
        h.Invoked += (_, method, a) => { if (method == "buildChannelList") rows = a; };
        Assert.That(h.Load(), Is.True, "minimap: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 6; i++) p.Tick();
        mm.Notify();
        var list = h.Get(h.Entity, "m_channel");
        Assert.That(list, Is.Not.Null, "m_channel");
        bool Open() => h.Get(list, "selected") is true;
        Assert.That((asks, Open()), Is.EqualTo((0, false)), "no ask before the list opens");

        h.Invoke(list, "open");
        Assert.That((asks, Open()), Is.EqualTo((1, true)), "opening the list asks once");

        load1 = 90;
        rows = null;
        mm.Notify(keepListOpen: true);
        Assert.That(rows, Is.Not.Null, "the answer rebuilds the list");
        Assert.That(Rows(rows).Dropdown[0].TrimStart(), Does.EndWith("(Busy)"));
        Assert.That((asks, Open()), Is.EqualTo((1, true)), "the list stays open and the reopen does not ask again");

        h.Invoke(list, "close");
        Assert.That(asks, Is.EqualTo(1), "closing does not ask");
        h.Invoke(list, "open");
        mm.Notify();
        Assert.That((asks, Open()), Is.EqualTo((2, false)), "a DynamicChannel rebuild closes the open list");
        Assert.That(rt.Errors, Is.Empty);
    }
}
