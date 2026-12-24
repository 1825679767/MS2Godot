using System;
using System.Collections.Generic;
using Ms2.Formats.Text;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public sealed class NoticePvpStringTests
{
    [Test]
    public void PvpStringIds_CoversAll31ClientEntries()
    {
        Assert.That(PvpStringIds.Count(), Is.EqualTo(31));
        Assert.That(PvpStringIds.Key(0), Is.EqualTo("s_empty_string_PVP"));
        Assert.That(PvpStringIds.Key(1), Is.EqualTo("s_dualwin1"));
        Assert.That(PvpStringIds.Key(12), Is.EqualTo("s_dualwinnermessage"));
        Assert.That(PvpStringIds.Key(30), Is.EqualTo("s_teamprepare"));
        Assert.That(PvpStringIds.Key(-1), Is.Null);
        Assert.That(PvpStringIds.Key(31), Is.Null);
    }

    /// <summary>The global client's list (GMS2 @0x140485260) has no s_onepunchwin: the ids up to 14 are the same, the later ones are one lower.</summary>
    [Test]
    public void TheGlobalIdsAreOneLowerFromFifteenOn()
    {
        Assert.That(PvpStringIds.Count(true), Is.EqualTo(30));
        var global = Enumerable.Range(0, 30).Select(i => PvpStringIds.Key(i, true)).ToList();
        Assert.That(global, Is.EqualTo(Enumerable.Range(0, 31).Select(i => PvpStringIds.Key(i)).Where(k => k != "s_onepunchwin")));
        Assert.That((global[14], global[15], global[29]), Is.EqualTo(("s_freeforallwin", "s_guilddualprepare", "s_teamprepare")));
        Assert.That((PvpStringIds.Key(30, true), PvpStringIds.Key(-1, true)), Is.EqualTo(((string)null, (string)null)));
    }

    /// <summary>A PvP notice of the server shows the text its client's list has under the id, for every id of the data's client.</summary>
    [Test, GameData]
    public void EveryPvpIdOfTheDatasClientShowsItsOwnText()
    {
        var packs = TestData.Packs(DataSets.Dir());
        bool global = DataSets.Name == "gms2";
        var tables = GameTables.Shared(packs, "en");
        Assert.That(tables.Locale == "NA", Is.EqualTo(global));
        var raw = new Ms2.Formats.World.GameStrings(packs, "en").Table(PvpStringIds.StringFile, "name");
        var notices = new NoticeController { Tables = tables };
        int shown = 0;
        for (int id = 0; id < PvpStringIds.Count(global); id++)
        {
            if (!raw.TryGetValue(PvpStringIds.Key(id, global), out var text)) continue;
            Assert.That(tables.Pvp(id), Is.EqualTo(text), $"id {id}");
            shown++;
        }
        Assert.That(shown, Is.GreaterThanOrEqualTo(25));
        Assert.That(tables.Pvp(global ? 15 : 16), Is.EqualTo(raw["s_guilddualprepare"]));
        Assert.That(notices.Text(new StringIdText(true, 3, global ? 29 : 30, Array.Empty<string>(), "")), Is.EqualTo(raw["s_teamprepare"]));
    }

    [Test, GameData]
    public void NoticeController_Kind3ResolvesAndFormatsPvpStringsFromGameData()
    {
        var tables = new GameTables(TestData.Packs(DataSets.Dir()), "kr", "en");
        Assert.That(tables.PvpTexts.Count, Is.GreaterThanOrEqualTo(25));

        int withPlaceholder = -1;
        foreach (var kv in tables.PvpTexts)
            if (kv.Value.Contains("{0}")) { withPlaceholder = kv.Key; break; }
        Assert.That(withPlaceholder, Is.GreaterThan(0));

        var notices = new NoticeController { Tables = tables };
        Assert.That(notices.Text(new StringIdText(true, 3, 12, Array.Empty<string>(), "")), Is.Not.Empty);

        string formatted = notices.Text(new StringIdText(true, 3, withPlaceholder, new[] { "Hero" }, ""));
        Assert.That(formatted, Is.Not.Empty);
        Assert.That(formatted, Does.Contain("Hero"));

        string routed = null;
        notices.ChatLine = (msg, _) => routed = msg;
        notices.OnNotice(new NoticeMessage(4, 1, new StringIdText(true, 3, withPlaceholder, new[] { "Hero" }, ""), 0, 0));
        Assert.That(routed, Does.Contain("Hero"));
    }

    [Test]
    public void NoticeController_Kind5Flags40_InvokesForcedQuitBeforeMessageBox()
    {
        var order = new List<string>();
        var notices = new NoticeController
        {
            ForcedQuit = () => order.Add("quit"),
            MessageBox = (text, tag) => order.Add($"box:{text}:{tag}"),
        };

        notices.OnNotice(new NoticeMessage(5, 0x40, new StringIdText(false, 0, 0, Array.Empty<string>(), "disconnected"), 0, 0));
        Assert.That(order, Is.EqualTo(new[] { "quit", "box:disconnected:" }));
    }
}
