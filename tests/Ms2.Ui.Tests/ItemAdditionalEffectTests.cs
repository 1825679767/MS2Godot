using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// An item data's &lt;AdditionalEffect id level&gt; (ItemAdditionalEffect::Load, itemdatastruct.cpp:1687) and its tooltip rows:
/// the option block (astooltip.cpp:1266), the compact count (:1526) and a socket gem's option text (:1652), each over every
/// item that lists one (needs MS2_DATA).
/// </summary>
[NonParallelizable]   // the tooltip draw sets process-wide hooks
[DataFixture]
public class ItemAdditionalEffectTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static List<int> itemIds { get => idsBySet.Value; set => idsBySet.Value = value; }
    static readonly PerDataSet<List<int>> idsBySet = new();

    static PackSet Packs() => packs ??= TestData.Packs(DataSets.Dir());

    static UiModel NewModel() => new(new GameTables(Packs(), "en")) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f), HasLocalPlayer = true };

    static readonly Regex HasEffect = new("<AdditionalEffect[^>]*\\bid=\"[0-9]", RegexOptions.Compiled);
    static readonly Regex ItemId = new("<item id=\"([0-9]+)\"", RegexOptions.Compiled);

    /// <summary>Every item whose raw data lists an additional effect id: the KMS itemdata/*.xml rows, or the GMS2 per-item files.</summary>
    static List<int> ItemsWithEffects()
    {
        if (itemIds != null) return itemIds;
        var p = Packs();
        var ids = new SortedSet<int>();
        var perItem = PerItemFiles.Index(p);
        if (perItem.Count == 0)
        {
            foreach (var name in p.List("Xml"))
            {
                if (!name.StartsWith("itemdata/", StringComparison.OrdinalIgnoreCase)) continue;
                var root = XDocument.Parse(Encoding.UTF8.GetString(p.Read("Xml", name))).Root;
                foreach (var item in root.Elements("item"))
                    if (item.Descendants("AdditionalEffect").Any(e => ((string)e.Attribute("id") ?? "").Length > 0))
                        ids.Add(int.Parse((string)item.Attribute("id")));
            }
        }
        else
        {
            foreach (var (id, entry) in perItem)
                if (HasEffect.IsMatch(Encoding.UTF8.GetString(p.Read("Xml", entry)))) ids.Add(id);
        }
        return itemIds = ids.ToList();
    }

    /// <summary>The (id, level) pairs whose raw level sets &lt;UI visibleItemOption="0"&gt; (GMS2: UIProperty, level from BasicProperty).</summary>
    static List<(uint Id, ushort Level)> HiddenLevels()
    {
        var p = Packs();
        var hidden = new List<(uint, ushort)>();
        foreach (var name in p.List("Xml"))
        {
            bool kms = name.StartsWith("additional/", StringComparison.OrdinalIgnoreCase);
            bool gms = name.StartsWith("additionaleffect/", StringComparison.OrdinalIgnoreCase);
            if (!kms && !gms) continue;
            string text = Encoding.UTF8.GetString(p.Read("Xml", name));
            if (!text.Contains("visibleItemOption=\"0\"")) continue;
            var root = XDocument.Parse(text).Root;
            if (kms)
            {
                foreach (var a in root.Elements("additional"))
                    foreach (var l in a.Elements("level"))
                        if ((string)l.Element("UI")?.Attribute("visibleItemOption") == "0")
                            hidden.Add((uint.Parse((string)a.Attribute("id")), ushort.Parse((string)l.Attribute("level"))));
            }
            else
            {
                uint id = uint.Parse(Path.GetFileNameWithoutExtension(name));
                foreach (var l in root.Elements("level"))
                    if ((string)l.Element("UIProperty")?.Attribute("visibleItemOption") == "0")
                        hidden.Add((id, ushort.Parse((string)l.Element("BasicProperty")?.Attribute("level") ?? "1")));
            }
        }
        return hidden;
    }

    /// <summary>The expected rows: per id with the level at its index, the level when it exists and is shown on items, by its name when set.</summary>
    static (List<string> Shown, List<string> Hidden) Expected(GameTables t, ItemData d)
    {
        var shown = new List<string>();
        var hidden = new List<string>();
        for (int j = 0; j < d.AdditionalEffectIds.Count; j++)
        {
            uint id = uint.Parse(d.AdditionalEffectIds[j]);
            ushort level = d.AdditionalEffectLevels[j];
            var lv = t.Additional.GetLevel(id, level);
            if (lv == null) continue;
            string name = t.AdditionalDescription(id, level, "name");
            if (string.IsNullOrEmpty(name)) continue;
            (lv.VisibleItemOption ? shown : hidden).Add(name);
        }
        return (shown, hidden);
    }

    static ItemTooltip Tip(UiModel m, EquipItem r, int flags)
    {
        var tip = new ItemTooltip(m, flags);
        tip.Fill(Ms2.Ui.Hud.InventoryController.ToItem(r, m.Tables.Items));
        return tip;
    }

    [Test]
    [GameData]
    public void EveryItemEffectHasItsLevel()
    {
        var m = NewModel();
        int items = 0;
        foreach (int id in ItemsWithEffects())
        {
            var d = m.Tables.Items.Get(id);
            if (d == null || !d.HasAdditionalEffect) continue;
            items++;
            Assert.That(d.AdditionalEffectLevels, Has.Count.EqualTo(d.AdditionalEffectIds.Count), $"item {id}");
            Assert.That(d.AdditionalEffectLevels, Has.All.GreaterThan(0), $"item {id}");
        }
        TestContext.Out.WriteLine($"items with effects {ItemsWithEffects().Count}, read with ids {items}");
        Assert.That(items, Is.GreaterThan(2000));

        // the brief's sample item: two effects at level 1
        var sample = m.Tables.Items.Get(11120025);
        Assert.That(sample.AdditionalEffectIds, Is.EqualTo(new[] { "90050980", "90050982" }));
        Assert.That(sample.AdditionalEffectLevels, Is.EqualTo(new ushort[] { 1, 1 }));
    }

    [Test]
    [GameData]
    public void EveryHiddenLevelIsReadAsHidden()
    {
        var t = NewModel().Tables;
        var hidden = HiddenLevels();
        TestContext.Out.WriteLine($"levels with visibleItemOption 0: {hidden.Count}");
        Assert.That(hidden, Is.Not.Empty);
        foreach (var (id, level) in hidden)
        {
            var lv = t.Additional.GetLevel(id, level);
            Assert.That(lv?.Level, Is.EqualTo(level), $"effect {id} level {level}");
            Assert.That(lv.VisibleItemOption, Is.False, $"effect {id} level {level}");
        }
        // a level without the attribute keeps the UIProperty default
        Assert.That(t.Additional.GetLevel(90000001, 1).VisibleItemOption, Is.True);
    }

    [Test]
    [GameData]
    public void EveryItemShowsItsVisibleEffectRows()
    {
        var m = NewModel();
        var t = m.Tables;
        string row(string v) => ClientFormat.Format(t.Common("s_tooltip_itemoption_stat_row"), v);
        int items = 0, rows = 0, hiddenRows = 0, compact = 0;
        foreach (int id in ItemsWithEffects())
        {
            var d = t.Items.Get(id);
            if (d == null || !d.HasAdditionalEffect || d.IsPetItem || d.Subtype == 2) continue;
            var (shown, hidden) = Expected(t, d);
            var r = new EquipItem { Id = id, Uid = 1, Rarity = Math.Max(1, d.Rank), Amount = 1 };

            // the option block: with no rolled options the constant kind holds only these rows (the enchant gauge may follow)
            string status = (string)Tip(m, r, 0x200).Data["itemStatus"];
            if (shown.Count > 0)
                Assert.That(status, Does.StartWith(ClientFormat.Format(t.Common("s_tooltip_itemoption_kinds_constant"), string.Concat(shown.Select(row)))), $"item {id}");
            foreach (var h in hidden)
                if (!shown.Contains(h)) Assert.That(status, Does.Not.Contain(row(h)), $"item {id} hidden {h}");
            items++;
            rows += shown.Count;
            hiddenRows += hidden.Count;

            // the compact block counts them with the random (on GMS2 also the static) option picks
            var tip = Tip(m, r, 0x800);
            if (tip.Data.TryGetValue("itemStatus", out var c))
            {
                int total = (t.ItemOptions.PickCount(d, r.Rarity) ?? 0) + t.ItemOptions.StaticPickCount(d, r.Rarity) + shown.Count;
                if (total > 0)
                {
                    // the whole white run, so a count of 1 cannot match 12
                    Assert.That((string)c, Does.Contain("'>" + ClientFormat.Format(t.Common("s_maid_recipe_item_option"), total) + "</font>"), $"item {id}");
                    compact++;
                }
            }
        }
        TestContext.Out.WriteLine($"items {items}, shown rows {rows}, hidden rows {hiddenRows}, compact counts {compact}");
        // KMS 2109 items, 595 shown rows, 133 hidden, 133 compact counts; GMS2 2553, 741, 172, 223
        Assert.That(rows, Is.GreaterThan(500));
        Assert.That(hiddenRows, Is.GreaterThan(100));
        Assert.That(compact, Is.GreaterThan(100));
    }

    [Test]
    [GameData]
    public void EveryGemWithEffectsAddsThemToItsSocketRow()
    {
        var m = NewModel();
        var t = m.Tables;
        const int IntroMagicianCoat = 12200436;
        string Socket(int gem)
        {
            var r = new EquipItem { Id = IntroMagicianCoat, Uid = 1, Rarity = 1, Amount = 1 };
            r.Socket.MaxSlot = 1;
            r.Socket.Gems.Add(new SocketGem { GemId = gem });
            return (string)Tip(m, r, 0x200).Data["itemSocket"];
        }
        // a named effect shown on items, from the item sweep
        (string Id, ushort Level, string Name) named = default;
        foreach (int id in ItemsWithEffects())
        {
            var d = t.Items.Get(id);
            if (d == null || !d.HasAdditionalEffect) continue;
            for (int j = 0; j < d.AdditionalEffectIds.Count && named.Id == null; j++)
                if (t.Additional.GetLevel(uint.Parse(d.AdditionalEffectIds[j]), d.AdditionalEffectLevels[j]) is { VisibleItemOption: true }
                    && t.AdditionalDescription(uint.Parse(d.AdditionalEffectIds[j]), d.AdditionalEffectLevels[j], "name") is { Length: > 0 } n)
                    named = (d.AdditionalEffectIds[j], d.AdditionalEffectLevels[j], n);
            if (named.Id != null) break;
        }
        Assert.That(named.Id, Is.Not.Null);
        string extra = ClientFormat.Format(t.Common("s_tooltip_itemoption_socket_additional"), named.Name);

        int gems = 0, unnamed = 0, joined = 0, bare = 0;
        foreach (int id in ItemsWithEffects())
        {
            if (id / 1000000 != 40) continue;   // the socket gems
            var gd = t.Items.Get(id);
            if (gd == null || !gd.HasAdditionalEffect) continue;
            gems++;
            // no gem effect in the KMS2 or GMS2 data has a name (GetBuffName empty): the gem's row is its option text alone
            var (shown, _) = Expected(t, gd);
            if (shown.Count == 0) unnamed++;
            string before = Socket(id);
            // with a named effect added the row gains it: on its own line after the option text, or as the text when there is none
            gd.AdditionalEffectIds.Add(named.Id);
            gd.AdditionalEffectLevels.Add(named.Level);
            string after = Socket(id);
            gd.AdditionalEffectIds.RemoveAt(gd.AdditionalEffectIds.Count - 1);
            gd.AdditionalEffectLevels.RemoveAt(gd.AdditionalEffectLevels.Count - 1);
            Assert.That(after, Is.Not.EqualTo(before), $"gem {id}");
            // :1664-1670: the option text gains the effect on its own line, or is the effect when the gem has no option text
            string option = new ItemTooltip(m, 0x200).GemOptionText(gd);
            if (option.Length == 0) { Assert.That(after, Does.Contain(named.Name).And.Not.Contain(extra), $"gem {id}"); bare++; }
            else { Assert.That(after, Does.Contain(option + "\n" + extra), $"gem {id}"); joined++; }
        }
        TestContext.Out.WriteLine($"gems with effects {gems}, unnamed {unnamed}, added effect {named.Id} level {named.Level}, after option text {joined}, alone {bare}");
        Assert.That(gems, Is.GreaterThan(0));
        Assert.That(joined, Is.GreaterThan(0));
        Assert.That(unnamed, Is.EqualTo(gems));
    }
}
