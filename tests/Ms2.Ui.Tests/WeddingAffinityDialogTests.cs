using Ms2.Avm2;
using Ms2.Formats.Pack;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// UIWeddingAffinityDialog (uiweddingaffinitydialog.cpp, UI id 0x4f95, movie uiweddingaffinitydialog) as
/// <see cref="WeddingAffinityDialogController"/>: the history text OnLoadComplete hands the movie's setHistory, over every log entry type
/// the data's s_wedding_dialog_exp_* strings name.
/// </summary>
[DataFixture]
public class WeddingAffinityDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static PackSet Packs() => packs ??= TestData.Packs(DataSets.Dir());

    const long Now = 1_780_000_000;

    static WeddingProxyState Proxy(params WeddingLogEntry[] log) => new(1, 2, Now - 86400, Now - 3 * 86400,
        new WeddingPartner(10, 1, "Me", true), new WeddingPartner(20, 2, "You", true), 0, "", "", "", "", log);

    [Test]
    [GameData]
    public void TheHistoryIsTheDailyLineThenOneLinePerLogEntry()
    {
        var p = Packs();
        var model = new UiModel(new Ms2.Ui.GameTables(p, "en"));
        var log = new[] { new WeddingLogEntry(2, 700, Now - 7200), new WeddingLogEntry(3, 50, Now - 3600) };
        var c = new WeddingAffinityDialogController { ProxyOf = () => Proxy(log), Now = () => Now };
        Open(c, model);

        long daily = model.Tables.Wedding.RewardExp(WeddingTable.MarriedLife, 0, Now);
        int days = WeddingTable.DayNumberDifference(Now - 3 * 86400, Now);
        var lines = c.History.Split('\n');
        TestContext.WriteLine($"{DataSets.Name}: daily {daily} x {days} days; history:\n{c.History}");
        Assert.That(lines.Length, Is.EqualTo(1 + log.Length), "the daily line and a line per entry");
        Assert.That(lines[0], Is.EqualTo(ClientFormatOf(model, "s_wedding_dialog_exp_1", daily * days, days)));
        for (int i = 0; i < log.Length; i++)
        {
            var t = MsTime.LocalTm(log[i].Time);
            string date = ClientFormatOf(model, "s_common_year_month_day_hour", t.Year, t.Month, t.Day, t.Hour);
            Assert.That(lines[i + 1], Is.EqualTo($"[{date}] " + ClientFormatOf(model, $"s_wedding_dialog_exp_{log[i].Type}", log[i].Amount)), $"entry {i}");
        }
    }

    [Test]
    [GameData]
    public void EveryLogEntryTypeTheDataNamesHasItsText()
    {
        var model = new UiModel(new Ms2.Ui.GameTables(Packs(), "en"));
        int found = 0;
        for (int type = 1; type < 40; type++)
        {
            string text = model.Tables.Common($"s_wedding_dialog_exp_{type}");
            if (string.IsNullOrEmpty(text)) continue;
            found++;
            var c = new WeddingAffinityDialogController { ProxyOf = () => Proxy(new WeddingLogEntry((ushort)type, 123, Now)), Now = () => Now };
            Open(c, model);
            Assert.That(c.History.Split('\n')[1], Does.Contain("123").Or.Not.Contain("{0}"), $"type {type}: {text}");
        }
        TestContext.WriteLine($"{DataSets.Name}: {found} s_wedding_dialog_exp_* strings");
        // the GMS2 string table has none of them: the client shows the empty text there too (data, not a client gap)
        if (DataSets.HoldsKmsData) Assert.That(found, Is.GreaterThan(1), "the data names log entry types");
    }

    [Test]
    [GameData]
    public void NoProxyYetShowsOnlyTheDailyLine()
    {
        var c = new WeddingAffinityDialogController { ProxyOf = () => null, Now = () => Now };
        Open(c, new UiModel(new Ms2.Ui.GameTables(Packs(), "en")));
        Assert.That(c.History, Does.Not.Contain("\n"));
    }

    static void Open(WeddingAffinityDialogController c, UiModel model)
    {
        var (rt, player) = TestData.Movies(Packs()).Open(c.Movie, r => r.Budget = 50_000_000);
        player.StageW = 1280; player.StageH = 720;
        var h = new UiHost(player, c, model);
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 5; i++) player.Tick();
        Assert.That(rt.Errors, Is.Empty);
    }

    static string ClientFormatOf(UiModel model, string key, params object[] a) => Ms2.Quest.ClientFormat.Format(model.Tables.Common(key) ?? "", a);
}
