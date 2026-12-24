using Ms2.Formats.Pack;
using Ms2.Quest;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The lines of an item tooltip the client always builds (FUN_1409e0d40, astooltip.cpp:4675): the guide text and the
/// trade lines of every kind of item, on both data sets.</summary>
[DataFixture]
public class ItemTooltipLinesTests
{
    static readonly PerDataSet<PackSet> packs = new();
    static PackSet Packs() => packs.Value ??= TestData.Packs(DataSets.Dir());

    // the tables and the item data are read once for the fixture; each test has its own model over them
    static readonly PerDataSet<GameTables> tables = new();
    static GameTables Shared => tables.Value ??= new GameTables(Packs(), "en");
    static readonly PerDataSet<List<ItemData>> items = new();
    static List<ItemData> AllItems() => items.Value ??= Shared.Items.Ids().Distinct().Select(Shared.Items.Get).Where(d => d != null).ToList();

    static UiModel NewModel() => new(Shared) { FeatureEnabledByName = f => LobbyFeatures.IsEnabled(Packs(), f), HasLocalPlayer = true };

    static UiModel With(UiModel m, params int[] features)
    {
        var names = features.Select(f => FeatureTable.Names[f - 1]).ToHashSet();
        var data = m.FeatureEnabledByName;
        m.FeatureEnabledByName = n => names.Contains(n) || data(n);
        return m;
    }

    static AsTooltip Tip(UiModel m, Item item, int flags = 0x80, Action<ItemTooltip> set = null)
    {
        var tip = new ItemTooltip(m, flags) { Owner = (2, "Solo") };
        set?.Invoke(tip);
        Assert.That(tip.Fill(item), Is.True);
        return tip.Data;
    }

    static Item Held(UiModel m, EquipItem r) => Ms2.Ui.Hud.InventoryController.ToItem(r, m.Tables.Items);
    const string Design = "item/ms2/01/11400607/48.m2u";
    static string Guide(AsTooltip t) => (string)t["itemGuideDescription"];
    static ItemData FirstItem(UiModel m, Func<ItemData, bool> pick) => AllItems().FirstOrDefault(pick);

    /// <summary>The bag tooltip has the table's guide text the tooltip by id has, whatever the kind of item.</summary>
    [Test]
    [GameData]
    public void TheBagTooltipHasTheGuideTextOfEveryKindOfItem()
    {
        var m = NewModel();
        var seen = new Dictionary<string, int>();
        var missing = new List<string>();
        foreach (var d in AllItems())
        {
            string kind = d.Type == 0x1a ? "gacha box" : d.Type == 0x19 ? "box" : d.IsInstallItem ? "install" : d.FunctionName == "InstallBillBoard" ? "billboard" : null;
            if (kind == null) continue;
            string guide = m.Tables.ItemDescription(d.Id, "guideDescription");
            if (guide.Length == 0 || (kind == "install" && m.Tables.Housing?.Get(d.Id) == null)) continue;
            var tip = new ItemTooltip(m, 0x80);
            tip.SetItemGuideDescription(Item.Create(d, 1));
            seen[kind] = seen.GetValueOrDefault(kind) + 1;
            if (!tip.Data.TryGetValue("itemGuideDescription", out var text) || !((string)text).Contains(guide)) missing.Add(kind + " " + d.Id);
        }
        TestContext.Out.WriteLine(string.Join(", ", seen.Select(s => s.Key + " " + s.Value)));
        Assert.That(seen.Keys, Is.SupersetOf(new[] { "gacha box", "box", "install" }));
        Assert.That(missing, Is.Empty);
    }

    /// <summary>FUN_1409dfba0 (:4466): the contents of a gacha box, the higher ranks first, each name once and in its rank's
    /// colour, between s_gachaitem_acquire and s_gachaitem_open_desc.</summary>
    [Test]
    [GameData]
    public void AGachaBoxListsItsContents()
    {
        var m = NewModel();
        int boxes = 0;
        foreach (var d in AllItems().Where(d => d.Type == 0x1a))
        {
            var drops = new List<ItemDropEntry>();
            int box = ItemTooltip.BoxId(d, m.Tables);
            if (box <= 0 || !m.Tables.IndividualDrops.GetBoxItems(m.Tables.Items, box, m.Player.JobGroup, m.Player.Gender, true, drops) || drops.Count == 0) continue;
            string text = Guide(Tip(m, Item.Create(d, 1)));
            Assert.That(text, Does.Contain("\n\n" + m.Tables.Common("s_gachaitem_acquire") + "\n<FONT"), d.Id.ToString());
            Assert.That(text, Does.Contain("</FONT>\n" + m.Tables.Common("s_gachaitem_open_desc")), d.Id.ToString());
            var ranks = System.Text.RegularExpressions.Regex.Matches(text, "<FONT color='#([0-9a-f]+)'>- (.*)\n</FONT>").ToList();
            var names = ranks.Select(r => r.Groups[2].Value).ToList();
            Assert.That(names, Is.Unique, d.Id.ToString());
            var always = drops.Where(x => x.Tooltip == 1).Select(x => m.Tables.ItemName(x.ItemId)).Distinct().Count();
            int all = drops.Select(x => m.Tables.ItemName(x.ItemId)).Distinct().Count();
            Assert.That(names.Count, Is.EqualTo(Math.Max(always, Math.Min(all, 15))), d.Id.ToString());
            // a name two rows give stands at its lower rank
            int first = drops.GroupBy(x => m.Tables.ItemName(x.ItemId)).Max(g => g.Min(x => x.Rank));
            string top = m.Tables.Items.TextColor(first).ToString("x");
            if (always == 0 && all <= 15) Assert.That(ranks[0].Groups[1].Value, Is.EqualTo(top), d.Id.ToString());
            boxes++;
        }
        TestContext.Out.WriteLine("boxes " + boxes);
        Assert.That(boxes, Is.GreaterThan(0));
    }

    /// <summary>The expiry notice of a gacha box's contents: with the GMS2 client (@0x1405451a0) it follows the periods of the items inside, not the
    /// box's own, which counts in the KMS client (FUN_1409dfba0, :4508).</summary>
    [Test]
    [GameData]
    public void AGachaBoxWithAPeriodMarksWhatItsClientMarks()
    {
        var m = NewModel();
        string notice = m.Tables.Common("s_item_end_time_tooltip_expiration_notice");
        int boxOnly = 0, marked = 0;
        foreach (var d in AllItems().Where(d => d.Type == 0x1a))
        {
            var drops = new List<ItemDropEntry>();
            int box = ItemTooltip.BoxId(d, m.Tables);
            if (box <= 0 || !m.Tables.IndividualDrops.GetBoxItems(m.Tables.Items, box, m.Player.JobGroup, m.Player.Gender, true, drops) || drops.Count == 0) continue;
            bool inside = drops.OrderByDescending(x => x.Tooltip == 1).ThenBy(x => x.Rank).DistinctBy(x => m.Tables.ItemName(x.ItemId)).Any(x => m.Tables.Items.Get(x.ItemId).HasPeriod);
            bool shown = Guide(Tip(m, Item.Create(d, 1))).Contains(notice, StringComparison.Ordinal);
            if (d.Gms2 != null) Assert.That(shown, Is.EqualTo(inside), d.Id.ToString());
            else if (d.HasPeriod) Assert.That(shown, Is.True, d.Id.ToString());
            if (d.HasPeriod && !inside) boxOnly++;
            if (shown) marked++;
        }
        TestContext.Out.WriteLine($"{marked} with the notice, {boxOnly} with a period of the box alone");
        Assert.That(boxOnly, Is.Positive);
    }

    /// <summary>
    /// Every box item of the GMS2 data against the list its client shows (@0x14053b480: the function's last number, else the xml
    /// individualDropBoxId), for each gender and job: the same rows, and none that throws. A box the client looks up by the wrong word (a fifth
    /// number, a box of another function) shows nothing there; ours lists what it holds.
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void EveryBoxListsWhatTheClientLists()
    {
        var m = NewModel();
        int same = 0, more = 0, without = 0;
        var lost = new List<string>();
        var seen = new HashSet<(string, int, int)>();
        foreach (var d in AllItems().Where(d => d.Type == 0x19 && d.FunctionName.Contains("Box")).ToList())
        {
            int client = d.FunctionArgs.Count > 0 ? d.FunctionArgInt(d.FunctionArgs.Count - 1, 0) : d.FunctionXmlInt("individualDropBoxId");
            if (!seen.Add((d.FunctionName, client, ItemTooltip.BoxId(d, m.Tables)))) continue;
            bool any = false;
            foreach (int job in new[] { 1, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110 })
                foreach (int gender in new[] { 0, 1 })
                {
                    m.Player.JobGroup = job; m.Player.Gender = (byte)gender;
                    var drops = new List<ItemDropEntry>();
                    if (client != 0) m.Tables.IndividualDrops.GetBoxItems(m.Tables.Items, client, job, gender, true, drops);
                    var data = Tip(m, Item.Create(d, 1));
                    int rows = data.TryGetValue("itemPackageList", out var list) ? ((List<object>)list).Count : 0;
                    any |= rows > 0;
                    if (drops.Count > 0 && rows != drops.Count) lost.Add($"{d.Id} {d.FunctionName} job {job} gender {gender}: {rows} of {drops.Count}");
                    else if (drops.Count > 0) same++;
                    else if (rows > 0) more++;
                }
            if (!any) without++;
        }
        TestContext.Out.WriteLine($"{seen.Count} boxes: {same} lists as the client's, {more} the client leaves empty, {without} boxes without a list");
        Assert.That(lost, Is.Empty);
        Assert.That(same, Is.Positive);
    }

    /// <summary>Every set's items: by id with the GMS2 data (@0x140452610, a std::set), in the file's order with the KMS one.</summary>
    [Test]
    [GameData]
    public void ASetListsItsItemsInTheClientsOrder()
    {
        var m = NewModel();
        bool gms2 = Packs().Exists("Xml", "table/setitemoption.xml");
        var file = Ms2.Formats.Text.PackXml.Parse(Packs().Read("Xml", "table/setiteminfo.xml")).Root.Elements("set")
            .Select(e => ((string)e.Attribute("itemIDs") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList()).ToList();
        int unsorted = 0;
        foreach (var s in m.Tables.SetItems.All)
        {
            if (gms2) Assert.That(s.ItemIds, Is.Ordered, s.Id.ToString());
            else if (!s.ItemIds.SequenceEqual(s.ItemIds.Order())) unsorted++;
        }
        int inFile = file.Count(l => !l.SequenceEqual(l.Order()));
        TestContext.Out.WriteLine($"gms2 {gms2}: {file.Count} rows, {inFile} not by id in the file, {unsorted} listed so");
        Assert.That(inFile, Is.GreaterThan(0));
        if (!gms2) Assert.That(unsorted, Is.GreaterThan(0));
    }

    /// <summary>
    /// The lines of a pet study book in a pet's socket (@0x140548bf0): the step the pet has reached is active and the others are
    /// disabled, all are active before the first step; the first goes after the option text, each on a line of its own.
    /// </summary>
    [Test]
    [GameData("gms2")]   // the KMS client has no such lines: APetStudyBookAddsNoLinesOnKmsData
    public void APetStudyBookShowsTheStepThePetReached()
    {
        var m = With(NewModel(), 0x94);
        var pet = AllItems().First(d => d.IsPetItem);
        var books = AllItems().Where(d => d.FunctionName == "PetStudy" && d.FunctionXmlInts("enableLevels").Count > 0).ToList();
        Assert.That(books, Is.Not.Empty);
        foreach (var book in books)
        {
            var steps = book.FunctionXmlInts("enableLevels");
            var tip = new ItemTooltip(m, 0x80);
            string Line(int i, bool on) => ClientFormat.Format(m.Tables.Common("s_tooltip_itemoption_pet_studybook_additional_with_level" + (on ? "" : "_disabled")),
                m.Tables.AdditionalDescription((uint)book.FunctionXmlInts("effectIDs")[i], (ushort)book.FunctionXmlInts("effectLevels")[i], "name"), steps[i]);
            Assert.That(Line(0, true), Is.Not.EqualTo(Line(0, false)));
            for (int at = -1; at < steps.Count; at++)
            {
                int level = at < 0 ? 0 : steps[at];
                var lines = tip.PetStudyOptions(book, (ushort)level);
                Assert.That(lines, Is.EqualTo(steps.Select((_, i) => Line(i, at < 0 || i == at))), $"{book.Id} level {level}");
                Assert.That(PetSocket(m, pet, book, level), Does.Contain(lines[0]).And.Contain(lines[^1]), $"{book.Id} level {level}");
            }
            TestContext.Out.WriteLine($"{book.Id}: steps {string.Join(",", steps)}");
        }
    }

    static string PetSocket(UiModel m, ItemData pet, ItemData book, int level)
    {
        var r = new EquipItem { Id = pet.Id, Uid = 1, Rarity = 1, Amount = 1, PetLevel = (short)level };
        r.Socket.MaxSlot = 1;
        r.Socket.Gems.Add(new SocketGem { GemId = book.Id });
        return Tip(m, Held(m, r)).TryGetValue("itemSocket", out var s) ? (string)s : "";
    }

    [Test]
    [GameData("kms")]   // the GMS2 data's lines: APetStudyBookShowsTheStepThePetReached
    public void APetStudyBookAddsNoLinesOnKmsData()
    {
        var m = With(NewModel(), 0x94);
        var pet = AllItems().First(d => d.IsPetItem);
        var books = AllItems().Where(d => d.FunctionName == "PetStudy").ToList();
        foreach (var book in books)
        {
            string socket = PetSocket(m, pet, book, 1);
            foreach (var line in new ItemTooltip(m, 0x80).PetStudyOptions(book, 1).Where(l => l.Length > 0)) Assert.That(socket, Does.Not.Contain(line), book.Id.ToString());
        }
        TestContext.Out.WriteLine($"{books.Count} books");
    }

    /// <summary>
    /// The drop box of every box with a key and every box sold in a limited quantity. The GMS2 client (@0x140cfdff0) reads the
    /// function's last word, the xml individualDropBoxId without one; the KMS client param1, the sixth word without it.
    /// </summary>
    [Test]
    [GameData]
    public void ABoxWithAKeyShowsTheBoxItOpens()
    {
        var m = NewModel();
        int other = 0, limited = 0, gms2 = 0;
        var empty = new List<int>();
        var rows = new List<(ItemDropEntry, bool)>();
        foreach (var d in AllItems())
        {
            if (d.Gms2 != null) gms2++;
            int box = ItemTooltip.BoxId(d, m.Tables);
            if (d.FunctionName == "OpenItemBoxWithKey")
            {
                int first = d.FunctionParam1, last = d.FunctionArgs.Count > 5 && int.TryParse(d.FunctionArgs[5], out int b) ? b : 0;
                Assert.That(box, Is.EqualTo(d.Gms2 != null ? last : first != 0 ? first : last), d.Id.ToString());
                if (int.TryParse(d.FunctionArgs[0], out int word) && word != 0 && last != 0 && word != last) other++;
            }
            else if (d.FunctionName == "OpenItemBoxLimitedQuantity")
            {
                Assert.That(d.FunctionXmlInt("individualDropBoxId"), Is.Not.Zero, d.Id.ToString());
                Assert.That(box, Is.EqualTo(d.Gms2 != null ? d.FunctionXmlInt("individualDropBoxId") : 0), d.Id.ToString());
                limited++;
            }
            else continue;
            if (box == 0) continue;
            rows.Clear();
            m.Tables.IndividualDrops.GetBoxItems(box, rows);
            if (rows.Count == 0) empty.Add(d.Id);
        }
        TestContext.Out.WriteLine($"{other} with another list in the first word, {limited} of a limited quantity, no rows: {string.Join(" ", empty)}");
        if (gms2 > 0) Assert.That(other, Is.Positive);
        // the global files have the limited boxes for one locale only, so the rule is also checked on a made item
        var made = new ItemData { FunctionName = "OpenItemBoxLimitedQuantity", FunctionParameter = "<xmlData individualDropBoxId=\"340000326\" cooldownTime=\"3\" />" };
        Assert.That(ItemTooltip.BoxId(made, m.Tables), Is.Zero, "the KMS client reads no box of that function");
        made.Gms2 = AllItems().Select(d => d.Gms2).FirstOrDefault(g => g != null) ?? new();
        Assert.That(ItemTooltip.BoxId(made, m.Tables), Is.EqualTo(340000326));
    }

    /// <summary>
    /// The tooltip of a GMS2 box with a key (@0x14053b480): the contents below it for subtype 17 (type 0x19 here), nothing for
    /// subtype 18 (0x1a). The KMS side is <see cref="ABoxWithAKeyShowsTheBoxItOpens"/>.
    /// </summary>
    [Test]
    [GameData("gms2")]
    public void OnlyABoxOfSubtype17ListsItsContents()
    {
        var m = NewModel();
        m.Player.JobGroup = 10;
        int listed = 0, none = 0;
        foreach (var d in AllItems().Where(d => d.FunctionName == "OpenItemBoxWithKey").ToList())
        {
            var drops = new List<ItemDropEntry>();
            m.Tables.IndividualDrops.GetBoxItems(m.Tables.Items, d.FunctionArgInt(5, 0), 10, m.Player.Gender, true, drops);
            var data = Tip(m, Item.Create(d, 1));
            bool list = d.Type == 0x19 && drops.Count > 0;
            Assert.That(data.ContainsKey("itemPackageList"), Is.EqualTo(list), $"{d.Id} type {d.Type}");
            if (list) { listed++; Assert.That((List<object>)data["itemPackageList"], Has.Count.EqualTo(drops.Count(r => m.Tables.Items.Get(r.ItemId) != null)), d.Id.ToString()); }
            else if (drops.Count > 0) none++;
        }
        TestContext.Out.WriteLine($"{listed} with a list, {none} of the other kind without");
        Assert.That(listed, Is.Positive);
        Assert.That(none, Is.Positive);
    }

    /// <summary>FUN_1409e0450 (:4562): a box with an item that expires says so; the notice follows an item life of the drop
    /// row, a period of the item and the box's end date.</summary>
    [Test]
    [GameData]
    public void ABoxWithAnExpiringItemHasTheNotice()
    {
        var m = NewModel();
        string notice = m.Tables.Common("s_item_end_time_tooltip_expiration_notice");
        Assert.That(notice, Is.Not.Empty);
        int with = 0, without = 0;
        foreach (var d in AllItems().Where(d => d.Type == 0x19))
        {
            int box = d.FunctionArgs.Count > 0 ? d.FunctionArgInt(d.FunctionArgs.Count - 1, 0) : d.HasFunctionXml ? d.FunctionXmlInt("individualDropBoxId") : 0;
            var drops = new List<ItemDropEntry>();
            if (box != 0) m.Tables.IndividualDrops.GetBoxItems(m.Tables.Items, box, m.Player.JobGroup, m.Player.Gender, true, drops);
            bool expires = drops.Any(x => x.LifeType != 0 || m.Tables.Items.Get(x.ItemId).HasPeriod);
            var tip = new ItemTooltip(m, 0x80);
            tip.SetItemGuideDescription(Item.Create(d, 1));
            Assert.That(Guide(tip.Data).EndsWith("\n" + notice, StringComparison.Ordinal), Is.EqualTo(expires), d.Id.ToString());
            if (expires) with++; else without++;
        }
        TestContext.Out.WriteLine($"with {with}, without {without}");
        Assert.That(with, Is.GreaterThan(0));
        Assert.That(without, Is.GreaterThan(0));
    }

    /// <summary>:2279-2341: an install item's level and trophy lines over the own housing grade, over the owner's in an owner's
    /// house, and the counts only outside of one.</summary>
    [Test]
    [GameData]
    public void AnInstallItemReadsTheHouseItIsIn()
    {
        var m = With(NewModel(), CubeLock.HousingLevelFeature);
        m.CubeOwnedCount = (_, _, _) => 7;
        m.CubeStockCount = (_, _, _) => 3;
        m.IsAchieveGradeCleared = (_, _) => true;
        m.RequireAchieveText = (id, grade) => $"trophy {id}/{grade}";
        var d = FirstItem(m, x => x.IsInstallItem && m.Tables.Housing.Get(x.Id) is { InteriorLevel: > 1, MoneyType: 1 });
        Assert.That(d, Is.Not.Null);
        var row = m.Tables.Housing.Get(d.Id);
        int need = Math.Max((int)row.InteriorLevel, m.Tables.CubeInteriors?.RequireLevel(row.CategoryIndex) ?? 0);
        string level = m.Tables.Common(0x6fa).Replace("{0}", need.ToString());
        string counts = m.Tables.Common(0x6fd).Replace("{0}", "3").Replace("{1}", "7");
        string Text() => Guide(Tip(m, Item.Create(d, 1)));

        m.HousingGrade = () => 0;
        Assert.That(Text(), Does.Contain(level).And.EndsWith(counts));
        m.HousingGrade = () => need;
        Assert.That(Text(), Does.Not.Contain(level).And.EndsWith(counts));
        m.CubeOwnedCount = m.CubeStockCount = (_, _, _) => 0;
        Assert.That(Text(), Does.Not.Contain(m.Tables.Common(0x6fd).Split('{')[0]));
        m.CubeOwnedCount = (_, _, _) => 7;

        var house = new HousingState();
        m.Housing = () => house;
        house.Apply(new ResponseCubeHouseOwner(5, 9, 0, 0), 5);
        Assert.That(house.InOwnersHouse, Is.True);
        house.Apply(new ResponseCubeOwnerTrophies(0, new[] { ((int)row.TrophyId, (int)row.TrophyLevel) }));
        Assert.That(Text(), Does.Contain(level).And.EndsWith(m.Tables.Common("s_construct_require_trophy").Replace("{0}", $"trophy {row.TrophyId}/{row.TrophyLevel}")));
        house.Apply(new ResponseCubeOwnerTrophies((ushort)need, Array.Empty<(int, int)>()));
        Assert.That(Text(), Does.Not.Contain(level).And.Not.Contain("trophy "));
    }

    /// <summary>:2261-2267: the level and adventure level a billboard needs, each only when the server set one.</summary>
    [Test]
    [GameData]
    public void ABillboardNamesTheLevelsItNeeds()
    {
        var m = NewModel();
        var d = FirstItem(m, x => x.FunctionName == "InstallBillBoard") ?? new ItemData { Id = 20600001, FunctionName = "InstallBillBoard" };
        string guide = m.Tables.ItemDescription(d.Id, "guideDescription");
        string Line(string key, int n) => (m.Tables.Common(key) ?? "").Replace("{0}", n.ToString());
        Assert.That(Guide(Tip(m, Item.Create(d, 1))), Is.EqualTo(guide));
        m.SpammerMinLevels = () => (20, 0);
        string level = Line("s_special_item_billboard_tooltip_limit_defence_spamer_level", 20);
        Assert.That(Guide(Tip(m, Item.Create(d, 1))), Is.EqualTo(guide + level));
        m.SpammerMinLevels = () => (20, 5);
        Assert.That(Guide(Tip(m, Item.Create(d, 1))), Is.EqualTo(guide + level + Line("s_special_item_billboard_tooltip_limit_defence_spamer_adventure_level", 5)));
    }

    /// <summary>FUN_1409d0710 (:2131) and FUN_1409d0a80 (:2186): a design that is still the template has common 0xf3, a made one
    /// no text, and a UGC block without a design the item's own.</summary>
    [Test]
    [GameData]
    public void ADesignedItemHasItsOwnText()
    {
        var m = NewModel();
        var d = FirstItem(m, x => x.HasCubeTextureMesh && m.Tables.ItemDescription(x.Id, "tooltipDescription").Length != 0 && !x.IsInstallItem);
        Assert.That(d, Is.Not.Null);
        AsTooltip Look(UgcLook look) => Tip(m, Held(m, new EquipItem { Id = d.Id, Uid = 7, Rarity = 1, Amount = 1, HasUgc = true, Ugc = look }));
        string own = m.Tables.ReservedWords.ReplaceValueWords(m.Tables.ItemDescription(d.Id, "tooltipDescription"), m.ShownSelfName);

        var template = Look(new UgcLook { Uid = 1 });
        Assert.That(template["itemDescription"], Is.EqualTo(m.Tables.Common(0xf3)));
        Assert.That(Guide(template), Is.Empty);
        var made = Look(new UgcLook { Uid = 99, Flag30 = 1, Url = Design });
        Assert.That(made["itemDescription"], Is.EqualTo(""));
        Assert.That(Guide(made), Is.Empty);
        var bare = Look(new UgcLook { Uid = 99 });
        Assert.That(bare["itemDescription"], Is.EqualTo(own));
        Assert.That(Guide(bare), Is.EqualTo(m.Tables.ItemDescription(d.Id, "guideDescription")));

        m.CubeOwnedCount = (id, uid, ugc) => id == d.Id && uid == 7 && ugc == 99 ? 4 : 0;
        Assert.That(Guide(Look(new UgcLook { Uid = 99, Flag30 = 1, Url = Design })), Is.EqualTo(m.Tables.Common(0x6fd).Replace("{0}", "0").Replace("{1}", "4")));
    }

    /// <summary>SetItemSellPrice (:1766-1846): every item has its trade lines; only an install item without a housing row has
    /// none, and in the GMS2 client that one has them too.</summary>
    [Test]
    [GameData]
    public void EveryItemHasItsTradeLines()
    {
        var m = With(NewModel(), 0x3a, 0x8d);
        m.CanBreakItem = it => it.Data.Id % 2 == 0;
        var wrong = new List<string>();
        int skins = 0, pets = 0;
        string noBreak = m.Tables.Common("s_invalid_break_skinitem"), pet = m.Tables.Common("s_word_limit_petcompose") ?? "";
        foreach (var d in AllItems())
        {
            var tip = new ItemTooltip(m, 0x80);
            tip.SetNotExchange(Item.Create(d, 1));
            bool none = d.IsInstallItem && d.Gms2 == null && m.Tables.Housing.Get(d.Id) == null;
            if (tip.Data.TryGetValue("notExchange", out var o) == none) { wrong.Add($"{d.Id} member"); continue; }
            if (none) continue;
            string text = (string)o;
            if (d.HasSkinType) { skins++; if (text.Contains(noBreak) != (d.Id % 2 != 0)) wrong.Add($"{d.Id} dismantle"); }
            if (d.IsPetItem && pet.Length != 0) { pets++; if (text.EndsWith(pet, StringComparison.Ordinal) != (m.Tables.Pets.TypeOf((uint)d.PetId) == 0)) wrong.Add($"{d.Id} pet"); }
        }
        TestContext.Out.WriteLine($"skins {skins}, pets {pets}");
        Assert.That(skins, Is.GreaterThan(1000));
        Assert.That(wrong, Is.Empty);
    }

    /// <summary>A gem that cannot be traded takes the item's trade line with it (CanTradeItem's gem test), and a move-disabled
    /// item names the character it is stored with; both had no trade lines at all.</summary>
    [Test]
    [GameData]
    public void GemsAndAStoredCharacterShowInTheTradeLines()
    {
        var m = With(NewModel(), 0xcf);
        m.CanBreakItem = _ => true;
        var coat = FirstItem(m, x => x.IsEquipItem && !x.HasSkinType && x.ShopSell && !x.MoveDisable && !x.IsPetItem);
        Assert.That(coat, Is.Not.Null);
        string Gemmed(int gem)
        {
            var r = new EquipItem { Id = coat.Id, Uid = 3, Rarity = 1, Amount = 1 };
            r.Transfer.Rule = 4;
            r.Enchant.HistoryEnabled = true;
            r.Socket.MaxSlot = 1;
            if (gem != 0) r.Socket.Gems.Add(new SocketGem { GemId = gem });
            return (string)Tip(m, Held(m, r))["notExchange"];
        }
        Assert.That(Gemmed(0), Is.EqualTo(""));
        int gems = 0;
        foreach (var gem in AllItems().Where(x => x.IsGemstone))
        {
            bool free = ItemTradeRules.GemRuleTrades(gem);
            Assert.That(Gemmed(gem.Id).Contains(m.Tables.Common("s_word_item_limit_trade")), Is.EqualTo(!free), gem.Id.ToString());
            gems++;
        }
        Assert.That(gems, Is.GreaterThan(0));

        var stay = new ItemData { Id = coat.Id, Type = coat.Type, MoveDisable = true, ShopSell = true };
        var stored = new EquipItem { Id = coat.Id, Uid = 4, Rarity = 1, Amount = 1, BindingId = 8, BindingName = "Keeper" };
        stored.Transfer.Rule = 4;
        stored.Enchant.HistoryEnabled = true;
        var keep = Item.Create(stay, 1);
        keep.Record = stored;
        string text = (string)Tip(m, keep)["notExchange"];
        Assert.That(text, Does.Contain((m.Tables.Common("s_word_item_limit_moveDisable_store_in") ?? "").Replace("{0}", "Keeper")));
    }

    /// <summary>FUN_1409cb7b0 (:1425): every merge stone shows the whole range of its first stat and first special option, a
    /// rate as a percentage; it had no option text at all.</summary>
    [Test]
    [GameData]
    public void EveryMergeStoneShowsItsOptionRange()
    {
        var m = NewModel();
        int stones = 0, rates = 0;
        foreach (var d in AllItems().Where(d => d.Subtype == 2 || ItemMergeOptionTable.IsGms2Stone(d)))
        {
            if (m.Tables.MergeOptions.Find(null, d) is not { } slot) continue;
            var tip = new ItemTooltip(m, 0x80);
            tip.Fill(Item.Create(d, 1));
            Assert.That(tip.Data.ContainsKey("itemStatus"), Is.False, d.Id.ToString());
            var shown = new[] { slot.FirstOrDefault(o => o.Stat != -1), slot.FirstOrDefault(o => o.Special != 0) }
                .Where(o => o != null && ItemMergeOptionTable.IsSet(o.FirstMin, o.FirstMax)).ToList();
            Assert.That(tip.Data.ContainsKey("itemMerge"), Is.EqualTo(shown.Count != 0), d.Id.ToString());
            if (shown.Count == 0) continue;
            string text = (string)tip.Data["itemMerge"];
            foreach (var o in shown)
            {
                bool rate = o.Stat != -1 ? m.Tables.ItemOptions.IsStatRate(o.Stat) : m.Tables.ItemOptions.IsSpecialRate(o.Special);
                string Value(int v) => rate ? (v / 10m).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%" : v.ToString();
                Assert.That(text, Does.Contain(o.Stat != -1 ? m.Tables.StatName(o.Stat) : m.Tables.SpecialAbilityName(o.Special)), d.Id.ToString());
                Assert.That(text, Does.Contain(Value(o.FirstMin)).And.Contain(Value(o.FirstMax)), d.Id.ToString());
                if (rate) rates++;
            }
            stones++;
        }
        TestContext.Out.WriteLine($"stones {stones}, rates {rates}");
        Assert.That(stones, Is.GreaterThan(0));
        Assert.That(rates, Is.GreaterThan(0));
    }

    /// <summary>FUN_1409cf4d0 (:1970): how long the item of a shop product lasts, before the item data's own period.</summary>
    [Test]
    [GameData]
    public void AShopItemShowsItsLife()
    {
        var m = NewModel();
        var d = FirstItem(m, x => !x.HasPeriod && !x.PCBang && x.Type == 1);
        string Text(ShopItemLife? life)
        {
            var item = Item.Create(d, 1);
            item.ShopLife = life;
            return Tip(m, item, 4).TryGetValue("itemUsePeriod", out var t) ? (string)t : null;
        }
        string C(string key, params object[] args) => Ms2.Quest.ClientFormat.Format(m.Tables.Common(key), args);
        Assert.That(Text(null), Is.Null);
        Assert.That(Text(new ShopItemLife(1, 0, 0)), Is.Null);
        Assert.That(Text(new ShopItemLife(2, 0, 0)), Is.Null);
        Assert.That(Text(new ShopItemLife(1, 7 * 1440 + 61, 0)), Is.EqualTo(C("s_item_end_time_tooltip",
            C("s_item_word_d", 7) + " " + C("s_item_word_h", 1) + " " + C("s_item_word_m", 1))));
        long end = 1_700_000_000;
        var t = Ms2.Net.MsTime.LocalTm(end);
        Assert.That(Text(new ShopItemLife(2, 0, end)), Is.EqualTo(C("s_item_end_time_tooltip_expiration",
            C("s_item_end_time", t.Year, t.Month, t.Day, t.Hour, t.Minute))));
        Assert.That(Text(new ShopItemLife(3, 0, 0)), Is.EqualTo(C("s_item_end_time_tooltip_expirationtype_weekly", 1)));
        Assert.That(Text(new ShopItemLife(4, 2, 0)), Is.EqualTo(C("s_item_end_time_tooltip_expirationtype_monthly", 2)));
        var period = FirstItem(m, x => x.HasPeriod && x.Type == 1);
        if (period == null) return;
        var sold = Item.Create(period, 1);
        sold.ShopLife = new ShopItemLife(3, 1, 0);
        Assert.That(Tip(m, sold, 4)["itemUsePeriod"], Is.EqualTo(C("s_item_end_time_tooltip_expirationtype_weekly", 1)));
    }

    /// <summary>AddVipLimitRow (:4365) and AddWeddingLimitRow (:4381) come last, red until the player meets them; such an item had
    /// no rows at all.</summary>
    [Test]
    [GameData]
    public void VipAndWeddingItemsHaveTheirRows()
    {
        var m = NewModel();
        var d = new ItemData { Id = FirstItem(m, x => x.Type == 1).Id, Vip = true, Wedding = true };
        List<(string, string)> Rows() => ((List<object>)Tip(m, Item.Create(d, 1))["extraDescription"]).Cast<Dictionary<string, object>>()
            .Select(r => ((string)r["text"], (string)r["color"])).ToList();
        string vip = m.Tables.Common("s_word_item_limit_vip"), wedding = m.Tables.Common("s_word_item_limit_wedding") ?? "";
        Assert.That(vip, Is.Not.Empty);
        // a data set without the wedding text has no empty row for it
        void Expect(string vipColor, string weddingColor)
        {
            var want = wedding.Length != 0 ? new[] { (vip, vipColor), (wedding, weddingColor) } : new[] { (vip, vipColor) };
            Assert.That(Rows().TakeLast(want.Length).ToArray(), Is.EqualTo(want));
            Assert.That(Rows().Count, Is.GreaterThan(want.Length));
        }
        Expect("ff4040", "ff4040");
        m.IsVip = () => true;
        Expect("aaaaaa", "ff4040");
        m.IsWeddingInProgress = () => true;
        Expect("aaaaaa", "aaaaaa");
        foreach (var x in AllItems().Where(x => x.Vip || x.Wedding).Take(200))
            Assert.That(Tip(m, Item.Create(x, 1)).ContainsKey("extraDescription"), x.Id.ToString());
    }

    /// <summary>FUN_1409cd750 (:1736): an unwritten custom score has the double-click hint, a written one and a printed one
    /// have none.</summary>
    [Test]
    [GameData]
    public void OnlyAnUnwrittenScoreHasTheUseHint()
    {
        var m = NewModel();
        var note = FirstItem(m, x => x.IsScoreItem && x.CustomNote);
        Assert.That(note, Is.Not.Null);
        bool Hint(EquipItem r) => Tip(m, Held(m, r), 0x80, t => t.OwnerWearsUid = _ => false).ContainsKey("enableUseDbClick");
        Assert.That(Hint(new EquipItem { Id = note.Id, Uid = 4, Rarity = 1, Amount = 1, HasMusic = true }), Is.True);
        Assert.That(Hint(new EquipItem { Id = note.Id, Uid = 4, Rarity = 1, Amount = 1, HasMusic = true, MusicWriter = "A" }), Is.False);
        var printed = FirstItem(m, x => x.IsScoreItem && !x.CustomNote);
        if (printed != null) Assert.That(Hint(new EquipItem { Id = printed.Id, Uid = 4, Rarity = 1, Amount = 1 }), Is.False);
    }

    /// <summary>SetMaidInfo (:822): the own maid of a maid item gives its name and what she makes.</summary>
    [Test]
    [GameData]
    public void AMaidItemShowsHerNameAndHerWork()
    {
        var m = NewModel();
        var d = FirstItem(m, x => x.MaidId > 0 && m.Tables.MaidSpecialty(x.MaidId) != null && m.Tables.MaidInfo(x.MaidId) != null);
        if (d == null) Assert.Ignore("the data has no maid with a description");
        var book = new MaidBook();
        m.Maids = () => book;
        AsTooltip Tooltip() => Tip(m, Held(m, new EquipItem { Id = d.Id, Uid = 70, Rarity = 1, Amount = 1 }));
        void Maid(string name, byte work) => book.Apply(new UserMaidPacket.Add(new MaidRecord(0, 0, 70, 0, 0, 0, d.Id, d.MaidId, work, 0, 1, 0, 0, Array.Empty<int>(),
            new MaidProfile(Name: name))));
        string table = m.Tables.ItemName(d.Id);
        Assert.That(Tooltip().ContainsKey("itemManufacture"), Is.False);
        Maid("", 0);
        Assert.That(Tooltip()["itemName"], Is.EqualTo(table));
        Maid("Rose <b>", 0);
        Assert.That(Tooltip()["itemName"], Is.EqualTo(PlayerText.Escape("Rose <b>")));
        Assert.That(Tooltip().ContainsKey("itemManufacture"), Is.False);

        int recipe = m.Tables.MaidRecipeIds.FirstOrDefault(i => m.Tables.MaidRecipe(i) is { } x && m.Tables.ItemName(x.ProductItemId).Length != 0);
        Assert.That(recipe, Is.Not.Zero, "no recipe with a named product");
        string product = m.Tables.ItemName(m.Tables.MaidRecipe(recipe).ProductItemId);
        string C(int id, params object[] args) => Ms2.Quest.ClientFormat.Format(m.Tables.Common(id) ?? "", args);
        void Craft(int seconds) => book.Apply(new MaidCraftItemPacket.Set(1, new ManufactureRecord(0, 70, recipe, 0, seconds, 0)));
        Craft(3661);
        string span = C(0x7b3, 1) + C(0x7b4, 1) + C(0x7b5, 1) + C(0x7b6);
        Assert.That(Tooltip()["itemManufacture"], Is.EqualTo(C(0x7a3, product, span)));
        Maid("Rose", 1);
        Assert.That(Tooltip()["itemManufacture"], Is.EqualTo(C(0x7a4, product, span)));
        Craft(0);
        Assert.That(Tooltip()["itemManufacture"], Is.EqualTo(C(0x7a4, product, C(0x7b8))));
    }

    /// <summary>FUN_1409d1d80 (:2422): a quest book's row is the name of its quest, in the full layout only; the GMS2
    /// client (@0x140538520) looks up no quest and has no such row.</summary>
    [Test]
    [GameData]
    public void AQuestBookNamesItsQuest()
    {
        var m = NewModel();
        m.Quests = Ms2.Quest.QuestTable.Load(Packs(), new[] { "en" }, LobbyFeatures.LocaleOf(Packs()), f => LobbyFeatures.IsEnabled(Packs(), f));
        var books = AllItems().Where(x => x.FunctionName == "QuestStart" && m.Tables.ItemDescription(x.Id, "mainDescription").Length == 0).ToList();
        if (books.Count == 0)
        {
            var book = new ItemData { Id = 30000001, FunctionName = "QuestStart" };
            book.FunctionArgs.Add("10000000");
            books.Add(book);
        }
        int named = 0;
        foreach (var d in books)
        {
            int quest = d.FunctionArgInt(0, 0);
            var full = Tip(m, Item.Create(d, 1));
            if (quest == 0) continue;
            if (d.Gms2 != null)
            {
                Assert.That(full.TryGetValue("statDescription", out var row) && row is Dictionary<string, object> shown && shown.ContainsKey("text"), Is.False, d.Id.ToString());
                continue;
            }
            string text = (string)((Dictionary<string, object>)full["statDescription"])["text"];
            Assert.That(text, Is.EqualTo(m.Quests.QuestName(quest)), d.Id.ToString());
            if (text.Length != 0) named++;
            Assert.That(Tip(m, Item.Create(d, 1), 0x880).ContainsKey("statDescription"), Is.False, d.Id.ToString());
        }
        TestContext.Out.WriteLine($"books {books.Count}, named {named}");
    }

    /// <summary>FUN_1409c7cc0 (:871): a blueprint's design shows its picture, the default one while the file is on its way.</summary>
    [Test]
    [GameData]
    public void ABlueprintShowsItsPicture()
    {
        var m = NewModel();
        const string url = "blueprint/ms2/01/900/900.png";
        string file = null;
        m.UgcBlueprintImage = u => u == url ? file : throw new InvalidOperationException(u);
        var item = Item.Create(new ItemData { Id = 35200000, Type = 0x16 }, 1);
        string Movie(UgcLook look, int flags = 0x80)
        {
            item.Record = new EquipItem { Id = 35200000, Uid = 5, Rarity = 1, Amount = 1, HasUgc = look != null, Ugc = look };
            return Tip(m, item, flags).TryGetValue("itemMovie", out var v) ? (string)v : null;
        }
        Assert.That(Movie(null), Is.Null);
        Assert.That(Movie(new UgcLook { Uid = 0, Url = url }), Is.Null);
        string waiting = m.Tables.CommonResource("DEFAULT_BLUEPRINT_TOOLTIP_IMAGE_PATH") ?? "";
        Assert.That(waiting, Is.Not.Empty);
        Assert.That(Movie(new UgcLook { Uid = 9, Url = url }), Is.EqualTo(waiting));
        file = "./Custom/Download/Blueprint/ms201_900_900.png";
        Assert.That(Movie(new UgcLook { Uid = 9, Url = url }), Is.EqualTo(file));
        Assert.That(Movie(new UgcLook { Uid = 9, Url = "" }), Is.EqualTo(""));
        Assert.That(Movie(new UgcLook { Uid = 9, Url = url }, 0xc0), Is.Null);
    }

    /// <summary>FUN_1409cd750: an equipment item has its hints while no break dialog is open, whichever window made the tooltip.</summary>
    [Test]
    [GameData]
    public void AnOpenBreakDialogTakesTheEquipHint()
    {
        var m = NewModel();
        var d = FirstItem(m, x => x.Type == 1);
        bool Hint() => Tip(m, Item.Create(d, 1), 0x80, t => t.OwnerWearsUid = _ => false).ContainsKey("enablePuton");
        Assert.That(Hint(), Is.True);
        int open = 0x4e8d;
        m.IsItemBreakDialogOpen = id => id == open;
        Assert.That(Hint(), Is.False);
        open = 0x4e8e;
        Assert.That(Hint(), Is.False);
        open = 0;
        Assert.That(Hint(), Is.True);
    }

    /// <summary>GetGemstoneOptionText (itemsocketsystemutil.cpp:1284): the option at the map's start position. No gem has a key of 17
    /// or more, where the lowest key is another one, so the constant options of every other item are read as a gem's too.</summary>
    [Test]
    [GameData]
    public void AGemNamesTheOptionItsMapStartsWith()
    {
        var m = NewModel();
        var tip = new ItemTooltip(m, 0x20);
        int gems = 0, differ = 0;
        foreach (var g in AllItems())
        {
            if (m.Tables.ItemOptions.ConstantOptions(g, g.Rank) is not { } c || c.Stat.Count == 0) continue;
            int first = c.Stat.Keys.Reverse().OrderBy(k => k % 17).First();
            Assert.That(tip.GemOptionText(g), Is.EqualTo(tip.StatValue(first, c.Stat[first])), g.Id.ToString());
            if (first != c.Stat.Keys.Min()) differ++;
            if (g.IsGemstone) gems++;
        }
        TestContext.Out.WriteLine($"gems {gems}, another first {differ}");
        Assert.That(gems, Is.GreaterThan(0));
        Assert.That(differ, Is.GreaterThan(0));
    }

    /// <summary>:1162 and :1223: a pet's constant option of value 0 keeps its row with empty texts.</summary>
    [Test]
    [GameData]
    public void APetOptionOfZeroHasAnEmptyRow()
    {
        var m = NewModel();
        var d = FirstItem(m, x => x.IsPetItem && m.Tables.Pets.Find((uint)x.PetId) != null && !x.HasStat(3));
        Assert.That(d, Is.Not.Null);
        string Text(int value)
        {
            var r = new EquipItem { Id = d.Id, Uid = 6, Rarity = 1, Amount = 1, PetLevel = 5 };
            r.Options.Stat[0][3] = value;
            return new ItemTooltip(m, 0).OptionDescription(Held(m, r));
        }
        string C(string key, params object[] args) => Ms2.Quest.ClientFormat.Format(m.Tables.Common(key) ?? "", args);
        string empty = C("s_tooltip_itemoption_stat_row", "") + C("s_tooltip_itemoption_stat_row_pet_constant_desc", "", "", "");
        Assert.That(Text(0), Does.Contain(empty));
        Assert.That(Text(7), Does.Not.Contain(empty));
    }

    /// <summary>FUN_1409d2cb0 (:2499): a shop item no lookup says is worn has both dye lines.</summary>
    [Test]
    [GameData]
    public void AShopItemHasTheRandomColorLineWithoutAWornLookup()
    {
        var m = NewModel();
        var d = FirstItem(m, x => m.Tables.ItemModels.ForItem(x) is { ColorEnabled: true, MultiColor: false } c && c.Palette != 0 && c.DefaultColor(0) < 0);
        Assert.That(d, Is.Not.Null);
        Assert.That(Tip(m, Item.Create(d, 1), 4)["customizeColor"], Is.EqualTo(m.Tables.Common(0x9b8) + "\n" + m.Tables.Common(0x9b7)));
    }

    /// <summary>FUN_1409d88e0 (:3359): a designed item and a written score show the limit line unless the own account may list
    /// them (FUN_1406a5a50).</summary>
    [Test]
    [GameData]
    public void ADesignTheAccountCannotListHasTheMarketLine()
    {
        var m = With(NewModel(), 0xa9);
        m.OwnAccountId = () => 10;
        var open = new ItemData { Id = 11300000, UccMesh = "m", EnableRegisterMeratMarket = true };
        bool Line(ItemData d, EquipItem r, int rarity = 1)
        {
            var item = Item.Create(d, rarity);
            item.Record = r;
            return Tip(m, item).ContainsKey("ugcItemLimitRegister");
        }
        EquipItem Design(long account) => new() { Id = 11300000, Uid = 1, HasUgc = true, Ugc = new UgcLook { Uid = 50, AccountId = account } };
        Assert.That(Line(open, Design(10)), Is.False);
        Assert.That(Line(open, Design(11)), Is.True);
        Assert.That(Line(new ItemData { Id = 11300000, UccMesh = "m" }, Design(10)), Is.True);
        var score = FirstItem(m, x => x.IsScoreItem && x.CustomNote);
        var sheet = new ItemData { Id = score.Id, Type = score.Type, Subtype = score.Subtype, CustomNote = true, MusicPlayCount = 5, EnableRegisterMeratMarket = true };
        if (!sheet.IsScoreItem) return;
        EquipItem Written(int uses, long owner = 10) => new() { Id = score.Id, Uid = 2, HasMusic = true, MusicWriter = "A", MusicOwnerId = owner, RemainUses = uses };
        Assert.That(Line(sheet, Written(5), 2), Is.False);
        Assert.That(Line(sheet, Written(4), 2), Is.True);
        Assert.That(Line(sheet, Written(5, 11), 2), Is.True);
    }
}
