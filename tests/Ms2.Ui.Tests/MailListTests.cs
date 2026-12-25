using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>CUserMail's packet handling (MailBook) and UIMailListDialog's rules (MailListController); the last tests run the
/// movie uimaillistdialog with its ActionScript (needs MS2_DATA).</summary>
[NonParallelizable]
[DataFixture]
public class MailListTests
{
    static MailInfo M(byte kind, long id, long sent, long expire = 100_000, long read = 0, long meso = 0) => new()
    {
        Kind = kind, Id = id, Sender = $"s{id}", Title = $"t{id}", SentTime = sent, ExpireTime = expire, ReadTime = read,
        Meso = new MailRange { Begin = meso },
    };

    static MailBook Book(params MailInfo[] mails)
    {
        var b = new MailBook(MailTexts.Empty());
        b.Apply(new MailMessage.Listed(mails), false, 0);
        return b;
    }

    [Test]
    public void TheBookKeepsNewIdsAndSetsTheListFlagsWhileOpen()
    {
        var b = Book(M(1, 10, 5), M(1, 11, 6));
        int counts = 0;
        b.MenuCount += () => counts++;
        b.Apply(new MailMessage.Listed(new[] { M(1, 10, 99), M(2, 12, 7) }), true, 0);
        Assert.That(b.Mails.Select(m => (m.Id, m.SentTime)), Is.EqualTo(new[] { (10L, 5L), (11L, 6L), (12L, 7L) }), "a known id is left");
        b.Apply(new MailMessage.EndList(), true, 0);
        Assert.That(b.ListRefresh, Is.True);
        b.Apply(new MailMessage.Deleted(11), true, 0);
        Assert.That((b.Find(11), b.ListRemoved), Is.EqualTo(((MailInfo)null, true)));
        long readId = 0;
        b.ReadMail += id => readId = id;
        b.Apply(new MailMessage.MarkedRead(10, 42), true, 0);
        Assert.That((b.Find(10).ReadTime, readId), Is.EqualTo((42L, 10L)));
        b.Apply(new MailMessage.New(3, false, 0), false, 0);
        Assert.That(b.Unread, Is.EqualTo(3));
        Assert.That(counts, Is.EqualTo(5), "the game menu's count after each mode");
        b.Apply(new MailMessage.Collected(999, false, 0, 1), true, 0);
        Assert.That(counts, Is.EqualTo(5), "an unknown mail returns before the count");
    }

    [Test]
    public void RemoveKeepsAMailHoldingSomethingUnlessForced()
    {
        var b = Book(M(1, 10, 5, meso: 100));
        Assert.That(b.Remove(10, false), Is.False);
        Assert.That(b.Remove(10, true), Is.True);
    }

    [Test]
    public void TabMailsAreAdsFirstThenNewestSent()
    {
        var b = Book(M(101, 1, 50), M(200, 2, 10), M(102, 3, 90), M(1, 4, 70), M(103, 5, 90));
        var c = new MailListController(b);
        // no movie: GetSelectedTab is -1, the system tab
        Assert.That(c.GetTabMails().Select(m => m.Id), Is.EqualTo(new long[] { 2, 5, 3, 1 }));
    }

    [Test]
    public void DaysLeftByTheExpiry()
    {
        var texts = MailTexts.Empty();
        texts.CommonByKey = k => k + "|{0}|{1}";
        var c = new MailListController(new MailBook(texts)) { ServerTime = () => 1000 };
        long hours2 = 1000 + 3600 * 2 + 60 * 5, days3 = 1000 + 86400 * 3 + 5;
        Assert.That(texts.Common(0x80b), Is.Not.Empty);
        Assert.That(c.DaysLeft(M(1, 1, 0, expire: 999), false), Is.EqualTo(texts.Common(0x80b)));
        Assert.That(c.DaysLeft(M(1, 1, 0, expire: hours2), false), Is.EqualTo(texts.Common(0x809)));
        Assert.That(c.DaysLeft(M(1, 1, 0, expire: hours2), true), Is.EqualTo(texts.CommonF(0x80a, 2L, 5L)));
        Assert.That(c.DaysLeft(M(1, 1, 0, expire: days3), false), Is.EqualTo(texts.CommonF(0x807, 3)));
        Assert.That(c.DaysLeft(M(1, 1, 0, expire: days3), true), Is.EqualTo(texts.CommonF(0x808, 3)));
        Assert.That(texts.CommonF(0x808, 3), Does.Contain("3"));
    }

    [Test]
    public void TheAmountsAddTheUnclaimedRangeAndTheAvailableBenefits()
    {
        var m = M(1, 1, 0, meso: 100);
        m.Benefits.Add(new MailBenefit { Type = 0, Sub = 0, Amount = 5 });
        m.Benefits.Add(new MailBenefit { Type = 2, Sub = 3, Amount = 7 });
        m.Benefits.Add(new MailBenefit { Type = 2, Sub = 1, Amount = 9, UsedTime = 1 });
        m.RedMeret = new MailRange { Begin = 4, Claim = 1 };
        Assert.That((MailListController.MesoAmount(m), MailListController.MeratAmount(m), MailListController.MeratRedAmount(m)),
            Is.EqualTo((105L, 7L, 0L)));
        // GetAvailableAmount (@0x14026a1f0) keeps a negative amount; the ranges count any begin other than 0
        var n = M(1, 1, 0);
        n.Benefits.Add(new MailBenefit { Type = 8, Sub = 0, Amount = -3 });
        n.RedMeret = new MailRange { Begin = -2 };
        Assert.That(MailListController.MeratRedAmount(n), Is.EqualTo(-5L));
        // FUN_1406909b0 tests IsUsed (@0x14026a170): a used benefit counts only with an amount above 0
        var u = M(1, 1, 0);
        u.Benefits.Add(new MailBenefit { Type = 0, Sub = 0, Amount = 0, UsedTime = 1 });
        Assert.That(u.HasClaimed(), Is.False);
        u.Benefits[0].Amount = 1;
        Assert.That(u.HasClaimed(), Is.True);
    }

    /// <summary>FUN_1419e9460 (uimaillistdialog.cpp:263): a benefit other than the merat kinds (2, 8) becomes a "token{n}"
    /// member holding FUN_1419e9400's price text, FUN_1418fec00(GetPayType(type), amount, false).</summary>
    [Test]
    [GameData]
    public void ABenefitIsATokenMemberWithItsPriceText()
    {
        var m = M(101, 7, 5);
        m.Benefits.Add(new MailBenefit { Type = 0, Sub = 0, Amount = 12345 });
        m.Benefits.Add(new MailBenefit { Type = 2, Sub = 0, Amount = 9 });    // merat: its own member, no token
        m.Benefits.Add(new MailBenefit { Type = 3, Sub = 0, Amount = 40 });
        m.Benefits.Add(new MailBenefit { Type = 4, Sub = 1, Amount = 5 });    // sub other than 0: skipped
        m.Benefits.Add(new MailBenefit { Type = 5, Sub = 0, Amount = 6, UsedTime = 1 });    // used: no amount, skipped
        var book = Book(m);
        var (_, c, _) = Load(book);
        var info = c.MailInfoMembers(7).ToDictionary(x => x.Item1, x => x.Item2);
        string first = (string)info["token1"], second = (string)info["token2"];
        Assert.That(info.Keys.Where(k => k.StartsWith("token")), Is.EqualTo(new[] { "token1", "token2" }));
        Assert.That(first, Does.Contain("12,345"));
        Assert.That(second, Does.Contain("40"));
        Assert.That(first, Is.EqualTo(c.PriceText(0, 12345)));
        Assert.That(second, Is.EqualTo(c.PriceText(3, 40)));
        Assert.That(first, Is.Not.EqualTo(second.Replace("40", "12,345")), "each pay type has its own icon");
    }

    /// <summary>A system mail's page says what a finger does while a finger was the last input. The mail itself keeps the
    /// template's text: a reply quotes it and goes to the server, and the page follows the next input.</summary>
    [Test]
    [GameData]
    public void AMailsPageIsWordedForAFingerAndTheMailIsNot()
    {
        const string text = "Double-click the box to open it.";
        var m = M(101, 7, 5);
        m.Content = "12";
        var texts = MailTexts.Empty();
        texts.Updated = id => id == 12 ? new MailTexts.SystemMail(12, "s", "t", text) : null;
        var player = M(1, 8, 5);
        player.Content = text;
        try
        {
            Ms2.Formats.World.TouchWords.On = true;
            var (_, c, _) = Load(Book(m, player));
            texts.Resolve(m);       // the book's own texts have no such template
            Assert.That(m.Content, Is.EqualTo(text), "the mail");
            string Page(long id) => (string)c.MailInfoMembers(id).Single(x => x.Item1 == "content").Item2;
            string page = Page(7);
            Assert.That(page, Is.EqualTo(Ms2.Formats.World.TouchWords.Swapped(text)).And.Not.EqualTo(text));
            Assert.That(m.Content, Is.EqualTo(text), "still the mail's own");
            Assert.That(Page(8), Is.EqualTo(text), "a player's words are theirs");
            Ms2.Formats.World.TouchWords.On = false;
            Assert.That(Page(7), Is.EqualTo(text), "the mouse again");
        }
        finally { Ms2.Formats.World.TouchWords.On = false; }
    }

    /// <summary>A phone draws the sign of each currency a letter can bring, and has it made before the window opens.</summary>
    [Test]
    [GameData]
    public void APhoneHasTheSignOfEachCurrencyALetterCanBring()
    {
        var (_, c, _) = Load(Book(M(101, 7, 5)));
        foreach (int type in new[] { 3, 4, 5, 6, 9, 10, 11, 12, 13 })
        {
            var line = PhoneMarkup.Plain(c.PriceText(type, 40), PhoneKit.White)[0];
            string sign = line.Icon ?? line.Runs.FirstOrDefault(r => r.Icon != null).Icon;
            Assert.That(PhoneMailWindow.Pictures, Does.Contain(sign), $"kind {type}");
        }
    }

    /// <summary>WeddingManager::ReadTicketMail (weddingmanager.cpp:1094): a kind 0x70 mail's xml becomes the nested "wedding"
    /// member, set before the sender (uimaillistdialog.cpp:508-512).</summary>
    [Test]
    [GameData]
    public void ATicketMailCarriesItsWeddingMember()
    {
        var m = M(0x70, 9, 5);
        var (_, c, _) = Load(Book(m));
        var halls = tables.WeddingHalls;
        int package = 0, hall = 0;
        for (int p = 1; p < 20 && hall == 0; p++)
            for (int h = 1; h < 20; h++)
                if (halls.FieldId(p, h, false) != 0) { package = p; hall = h; break; }
        if (hall == 0) { Assert.Ignore("no wedding hall in this data"); return; }
        long date = 1_700_000_000;
        m.Text68 = $"<ms2><wedding groom=\"Ann\" bride=\"Bo\" date=\"{date}\" package=\"{package}\" hall=\"{hall}\" cancelMail=\"1\"/></ms2>";
        var info = c.MailInfoMembers(9);
        Assert.That(info[0].Item1, Is.EqualTo("wedding"), "set before the sender");
        var w = c.ReadTicketMail(m).ToDictionary(x => x.Item1, x => x.Item2);
        var tm = Ms2.Net.MsTime.LocalTm(date);
        Assert.That(w["groom"], Is.EqualTo("Ann"));
        Assert.That(w["bride"], Is.EqualTo("Bo"));
        Assert.That(w["cancelMail"], Is.EqualTo(true));
        Assert.That(w["date"], Is.EqualTo(Ms2.Quest.ClientFormat.Format(tables.Common("s_common_year_month_day_hour"), tm.Year, tm.Month, tm.Day, tm.Hour)));
        Assert.That(w["hall"], Is.EqualTo(tables.MapName(halls.FieldId(package, hall, WeddingHallTable.IsNight(date)))));
        Assert.That((string)w["hall"], Is.Not.Empty);
        // a body that is not the ticket xml, or a mail of another kind, has none of it
        m.Text68 = null;
        Assert.That(c.ReadTicketMail(m), Is.Empty, "no body: the empty members, not an exception");
        m.Text68 = "no xml";
        Assert.That(c.ReadTicketMail(m), Is.Empty);
        Assert.That(c.MailInfoMembers(9)[0].Item1, Is.EqualTo("wedding"));
        var other = M(101, 4, 5);
        Assert.That(Load(Book(other)).Item2.MailInfoMembers(4).Select(x => x.Item1), Does.Not.Contain("wedding"));
    }

    /// <summary>MailItemSlot::vfunc_0 (mailitemslot.cpp:84): a slot of an ad or attachment shows its item's tooltip with the
    /// slot's value (m_nValue) as the use period in minutes (FUN_1409cf010, string 0xc2 over 0xc5 / 0xc6 / 199) and an empty
    /// "enablePuton"; a name that is not a mail slot has none.</summary>
    [Test]
    [GameData]
    public void AnAdSlotTooltipShowsTheItemWithItsValueAsTheUsePeriod()
    {
        var m = M(200, 8, 5);
        m.Ads[0] = new MailAd(15000001, 1, 1, 90, 0, 100, 80);        // 90 minutes: 1h 30m
        m.Ads[1] = new MailAd(15000001, 1, 1, 1500, 0, 100, 80);      // 1 day 1 hour
        var (h, c, _) = Load(Book(m));
        if (tables.Items.Get(15000001) == null) { Assert.Ignore("no item 15000001 in this data"); return; }
        h.Model.HasLocalPlayer = true;
        Assert.That(c.MailInfoMembers(8).Single(x => x.Item1 == "binding").Item2, Is.EqualTo(2));
        string one = Ms2.Quest.ClientFormat.Format(tables.Common(0xc2), Ms2.Quest.ClientFormat.Format(tables.Common(0xc6), 1)
            + " " + Ms2.Quest.ClientFormat.Format(tables.Common(199), 30));
        string two = Ms2.Quest.ClientFormat.Format(tables.Common(0xc2), Ms2.Quest.ClientFormat.Format(tables.Common(0xc5), 1)
            + " " + Ms2.Quest.ClientFormat.Format(tables.Common(0xc6), 1));
        var tip0 = c.GetSlotTooltip("MailListDialog.0");
        var tip1 = c.GetSlotTooltip("MailListDialog.1");
        Assert.That(tip0, Is.Not.Null);
        Assert.That(tip0["itemUsePeriod"], Is.EqualTo(one));
        Assert.That(tip1["itemUsePeriod"], Is.EqualTo(two));
        Assert.That(tip0["enablePuton"], Is.EqualTo(""));
        Assert.That(tip0.ContainsKey("name") || tip0.ContainsKey("itemName") || tip0.Count > 3, Is.True, "the item's own tooltip");
        Assert.That(c.GetSlotTooltip("MailListDialog.4"), Is.Null);
    }

    /// <summary>UIMailListDialog::FUN_1419e8b70 (@0x1419e8b70, uimaillistdialog.cpp:769): the ad bill dialog's tooltip callback
    /// gives the item tooltip (ASTooltip flags 0x20, FUN_1409e1770 of item id and rank) of the ad in the hovered row's slot,
    /// and nothing for a missing row, a nullish object or a mail that is gone.</summary>
    [Test]
    [GameData]
    public void TheAdBillRowTooltipIsTheTooltipOfThatRowsAd()
    {
        var adMail = new MailInfo { Kind = 200, Id = 56, Sender = "shop", Title = "ad", SentTime = 10, ExpireTime = 100_000, AdName = "Bundle", AdEnd = 5000 };
        var book = Book(adMail);
        var (h, c, _) = Load(book);
        var ids = ItemFunctionSweepTests.ItemIds(packs).Where(id => tables.Items.Get(id) != null).Take(2).ToList();
        adMail.Ads[1] = new MailAd(ids[0], 1, 1, 0, 0, 300, 250);       // slot 0 is empty: the rows are slots 1 and 3
        adMail.Ads[3] = new MailAd(ids[1], 1, 2, 0, 0, 300, 250);
        c.ServerTime = () => 1000;
        c.HasMerat = _ => true;
        h.Model.HasLocalPlayer = true;
        var bills = new List<MarketBillParam>();
        c.OpenMarketBill += bills.Add;
        c.OnCallback("onBuyAd", new object[] { "56" });
        var param = bills.Single();
        Assert.That(param.Tooltip, Is.Not.Null);
        var obj = new object();

        var row0 = param.Tooltip(new object[] { obj, 0.0 }, param);
        var row1 = param.Tooltip(new object[] { obj, 1.0 }, param);
        Assert.That(row0, Is.Not.Null);
        Assert.That(row0["itemName"], Is.EqualTo(tables.ItemName(ids[0])));
        Assert.That(row1["itemName"], Is.EqualTo(tables.ItemName(ids[1])));
        Assert.That(row1["itemGrade"], Is.EqualTo(2));
        Assert.That(param.Tooltip(new object[] { obj, 2.0 }, param), Is.Null);
        Assert.That(param.Tooltip(new object[] { null, 0.0 }, param), Is.Null);
        book.Remove(56, true);
        Assert.That(param.Tooltip(new object[] { obj, 0.0 }, param), Is.Null);
    }

    // ---- the movie ----

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static (UiHost, MailListController, List<IOutPacket>) Load(MailBook book)
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
            tables = GameTables.Shared(packs, "en");
        }
        book.Texts.CommonByKey = tables.Common;
        var sent = new List<IOutPacket>();
        var c = new MailListController(book) { ServerTime = () => 1000, Send = sent.Add, ShowBox = _ => { } };
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c, sent);
    }

    /// <summary>The opened mail shows its meso with grouped digits, below and above 1,000, on both data sets: the KMS movie's
    /// page takes the finished text, the GMS2 movie's page a number (GMS2 SetMailInfo 0x140db2370).</summary>
    [TestCase(999, "999")]
    [TestCase(1000, "1,000")]
    [TestCase(1234567, "1,234,567")]
    [GameData]
    public void TheOpenedMailShowsItsMeso(long meso, string shown)
    {
        var (h, c, _) = Load(Book(M(101, 7, 5, meso: meso), M(101, 8, 5)));
        c.SetMailInfo(7);
        var page = h.Invoke(h.Child("m_contents"), "getChildAt", 0);
        Assert.That(Rt.ToBoolean(h.Get(h.Get(page, "meso"), "visible")), Is.True, "the amount is there");
        Assert.That(Rt.ToString(h.Get(h.Get(page, "meso"), "text")), Is.EqualTo(shown));
        Assert.That(Rt.ToBoolean(h.Get(h.Get(page, "merat"), "visible")), Is.False, "no merat, no line");
    }

    static bool Arrow(UiHost h, string name) => Rt.ToBoolean(h.Get(h.Child(name), "enabled"));

    static int Rows(UiHost h) => Rt.ToInt32(h.Get(h.Get(h.Child("m_list"), "dataProvider"), "length"));

    [Test]
    [GameData]
    public void TheMovieListsTheTabPageAndAsksForTheMailsAtLoad()
    {
        var mails = Enumerable.Range(1, 16).Select(i => M(101, i, i)).Append(M(1, 100, 5)).Append(M(101, 200, 9, expire: 10)).ToArray();
        var book = Book(mails);
        var (h, c, sent) = Load(book);
        Assert.That(sent.OfType<MailListRequest>().Count(), Is.EqualTo(1), "SendMailMode0 at load");
        foreach (var fn in new[] { "setMailInfo", "getMailID", "readMail", "receiveMail", "onMailCount" })
            Assert.That(h.Get(h.Entity, fn), Is.Not.Null, $"the movie's {fn}");
        foreach (var child in new[] { "m_list", "m_tab", "m_page", "m_prev", "m_next", "m_checkAll" })
            Assert.That(h.Child(child), Is.Not.Null, child);
        book.Apply(new MailMessage.EndList(), true, 0);
        c.Process();
        Assert.That(book.ListRefresh, Is.False, "the frame clears the flag");
        int tab = Rt.ToInt32(h.Get(h.Child("m_tab"), "selectedIndex"));
        TestContext.WriteLine($"tab {tab}, rows {Rows(h)}");
        if (tab != 1)
        {
            // 17 system mails (one expired); page 0 holds the first 14 by sent time, the expired one among them not shown
            Assert.That(Rows(h), Is.EqualTo(13));
            Assert.That((Arrow(h, "m_prev"), Arrow(h, "m_next")), Is.EqualTo((false, true)), "page 0 of 2");
            Assert.That(c.OnCallback("onNextPage", Array.Empty<object>()), Is.False);
            Assert.That(c.Page, Is.EqualTo(1));
            Assert.That(Rows(h), Is.EqualTo(3));
            Assert.That((Arrow(h, "m_prev"), Arrow(h, "m_next")), Is.EqualTo((true, false)), "page 1 of 2");
        }
        c.OnCallback("onSelectMail", new object[] { "100" });
        Assert.That(sent.OfType<MailReadRequest>().Single().Id, Is.EqualTo(100));
        c.OnCallback("onSelectMail", new object[] { "3" });
        Assert.That(sent.OfType<MailReadRequest>().Select(r => r.Id), Is.EqualTo(new long[] { 100, 3 }));
    }

    [Test]
    [GameData]
    public void RemoveAsksFirstAndDeletesOnOk()
    {
        var book = Book(M(1, 7, 5, meso: 10), M(200, 8, 5));
        book.Find(8).AdEnd = 500;                                   // an expired ad goes at once
        var boxes = new List<MessageBoxData>();
        var (_, c, sent) = Load(book);
        c.ShowBox = boxes.Add;
        c.OnCallback("onRemove", new object[] { "8" });
        Assert.That(sent.OfType<MailDeleteRequest>().Single().Ids, Is.EqualTo(new long[] { 8 }));
        c.OnCallback("onRemove", new object[] { "7" });
        var box = boxes.Single();
        Assert.That(box.Args, Is.EqualTo(new[] { "7" }));
        Assert.That(box.Callback(0, box), Is.True);
        Assert.That(sent.OfType<MailDeleteRequest>().Last().Ids, Is.EqualTo(new long[] { 7 }));
        c.OnCallback("onRemove", new object[] { "0" });
        Assert.That(boxes, Has.Count.EqualTo(2), "no id: box 0x23d");
    }

    static AsTextField FindText(AsDisplayObject o, string text, bool contains = false)
    {
        if (o is AsTextField t && (contains ? t.Text.Contains(text, StringComparison.Ordinal) : t.Text == text)) return t;
        if (o is AsContainer c) foreach (var k in c.Children) if (FindText(k, text, contains) is { } r) return r;
        return null;
    }

    /// <summary>A system mail whose body holds the externalWeb word shows the link in the mail page's text field, and a left
    /// click on it fires the movie's TextEvent.LINK: TooltipManager.showTooltipTextLinkEvent asks getUserData
    /// "externalWeb" with the address, which opens it in the external browser (UIObject::vfunc_45, uiobject.cpp:128).</summary>
    [Test]
    [GameData]
    public void AClickOnTheMailBodyLinkOpensTheExternalAddress()
    {
        const string url = "http://host.example/guide/start";
        var book = Book(M(101, 5, 5));
        book.Find(5).Content = "$externalWeb:label," + url + ",1e90ff$";
        var (h, c, _) = Load(book);
        var opened = new List<string>();
        h.Model.OpenExternalWeb = opened.Add;
        var words = new ReservedWords(null, null);
        book.Texts.ReplaceObjectAndValueWords = words.ReplaceObjectWords;
        c.SetMailInfo(5);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        var field = FindText(h.Player.Root, "label");
        Assert.That(field, Is.Not.Null, "the body's link text is in a text field");
        var box = field.getCharBoundaries(0);
        var (gx, gy) = field.LocalToGlobal(box.x + box.width / 2, box.y + box.height / 2);
        h.Player.Click(gx, gy);
        Assert.That(opened, Is.EqualTo(new[] { url }));
        // a click beside the link text opens nothing
        h.Player.Click(gx + 400, gy);
        Assert.That(opened, Has.Count.EqualTo(1));
    }

    /// <summary>A player's mail (kinds 1 and 2, or a kind the client does not know) is shown as typed: markup in its
    /// sender, title or body is plain text, so a written link neither draws as a link nor opens anything on a click. The
    /// client hands the player's text to the movie unprocessed, with no host check on the opener
    /// (uimaillistdialog.cpp:487-551, uicommon.cpp:704-710); the escape is the one its chat input applies to typed text
    /// (texttohtml.cpp:708).</summary>
    [TestCase((byte)1)]
    [TestCase((byte)2)]
    [TestCase((byte)7)]
    [GameData]
    public void APlayerMailLinkIsShownAsTextAndOpensNothing(byte kind)
    {
        const string markup = "<a href='event:externalWeb,https://other.example/'>label</a>";
        var book = Book(M(kind, 5, 5));
        var mail = book.Find(5);
        mail.Content = markup;
        mail.Title = markup;
        mail.Sender = markup;
        var (h, c, _) = Load(book);
        var opened = new List<string>();
        h.Model.OpenExternalWeb = opened.Add;
        h.Model.OpenWebPage = opened.Add;
        c.SetMailInfo(5);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        var field = FindText(h.Player.Root, "<a href", true);
        Assert.That(field, Is.Not.Null, "the markup is shown literally");
        Assert.That(field.Text, Does.Contain("label</a>"));
        var box = field.getCharBoundaries(field.Text.IndexOf("label", StringComparison.Ordinal));
        var (gx, gy) = field.LocalToGlobal(box.x + box.width / 2, box.y + box.height / 2);
        h.Player.Click(gx, gy);
        Assert.That(opened, Is.Empty, "a player's link opens no page");
        // every text field the mail page shows holds the literal markup, never an active link
        var all = new List<AsTextField>();
        void Walk(AsDisplayObject o)
        {
            if (o is AsTextField t && t.Text.Contains("event:", StringComparison.Ordinal)) all.Add(t);
            if (o is AsContainer cc) foreach (var k in cc.Children) Walk(k);
        }
        Walk(h.Player.Root);
        Assert.That(all, Is.Not.Empty);
        foreach (var t in all)
        {
            var b = t.getCharBoundaries(0);
            var (x, y) = t.LocalToGlobal(b.x + b.width / 2, b.y + b.height / 2);
            h.Player.Click(x, y);
        }
        Assert.That(opened, Is.Empty);
    }

    /// <summary>A notice mail (kind 3) is the server's text: its template content holds the formatter's link (the
    /// returning player notice's play guide link), which stays a link and opens on a click, as for the system kinds.</summary>
    [Test]
    [GameData]
    public void ANoticeMailKeepsTheServersLink()
    {
        const string url = "http://host.example/guide";
        var book = Book(M(3, 5, 5));
        book.Find(5).Content = "<font color='#1e90ff'><a href='event:externalWeb," + url + "'><u>label</u></a></font>";
        var (h, c, _) = Load(book);
        var opened = new List<string>();
        h.Model.OpenExternalWeb = opened.Add;
        c.SetMailInfo(5);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(FindText(h.Player.Root, "<a href", true), Is.Null, "no markup is shown");
        var field = FindText(h.Player.Root, "label");
        Assert.That(field, Is.Not.Null);
        var box = field.getCharBoundaries(0);
        var (gx, gy) = field.LocalToGlobal(box.x + box.width / 2, box.y + box.height / 2);
        h.Player.Click(gx, gy);
        Assert.That(opened, Is.EqualTo(new[] { url }));
    }

    /// <summary>The list row's sender and title are html as well: a player's markup there is shown as typed, as on the
    /// mail page, and draws no link.</summary>
    [Test]
    [GameData]
    public void APlayerMailRowShowsItsMarkupAsTyped()
    {
        const string markup = "<a href='event:externalWeb,https://other.example/'>label</a>";
        var book = Book(M(1, 5, 5));
        book.Find(5).Title = markup;
        book.Find(5).Sender = markup;
        var (h, c, _) = Load(book);
        h.Set(h.Child("m_tab"), "selectedIndex", 1);
        c.OnCallback("onSelectTab", Array.Empty<object>());
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(Rows(h), Is.EqualTo(1));
        var shown = new List<AsTextField>();
        void Walk(AsDisplayObject o)
        {
            if (o is AsTextField t && t.Text.Contains("label", StringComparison.Ordinal)) shown.Add(t);
            if (o is AsContainer cc) foreach (var k in cc.Children) Walk(k);
        }
        Walk(h.Player.Root);
        Assert.That(shown, Is.Not.Empty, "the row is drawn");
        foreach (var t in shown)
        {
            Assert.That(t.Text, Does.Contain("<a href"), "shown as typed");
            Assert.That(t.htmlText, Does.Not.Contain("<A HREF"), "no link");
        }
    }

    /// <summary>The creation mail's address sits under a long body: the body is scrolled to it (the wheel over the field)
    /// and the click on the link where it is drawn opens it.</summary>
    [Test]
    [GameData]
    public void AClickOnAScrolledMailBodyLinkOpensTheExternalAddress()
    {
        const string url = "http://host.example/guide/start";
        var book = Book(M(101, 5, 5));
        book.Find(5).Content = string.Join("\n", Enumerable.Range(1, 30).Select(i => "line " + i)) + "\n$externalWeb:label," + url + ",1e90ff$\nend";
        var (h, c, _) = Load(book);
        var opened = new List<string>();
        h.Model.OpenExternalWeb = opened.Add;
        book.Texts.ReplaceObjectAndValueWords = new ReservedWords(null, null).ReplaceObjectWords;
        c.SetMailInfo(5);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        var field = FindText(h.Player.Root, "label", true);
        Assert.That(field, Is.Not.Null);
        Assert.That(field.maxScrollV, Is.GreaterThan(1), "the body is taller than its field");
        var (cx, cy) = field.LocalToGlobal(field.width / 2, field.height / 2);
        h.Player.MouseMove(cx, cy);
        for (int i = 0; i < 40; i++) h.Player.Wheel(-1);
        for (int i = 0; i < 5; i++) h.Player.Tick();
        Assert.That(field.scrollV, Is.GreaterThan(1), "the wheel scrolled the field");
        // where the link is drawn: its line relative to the first shown line
        int at = field.text.IndexOf("label", StringComparison.Ordinal);
        var box = field.getCharBoundaries(at);
        var first = field.getCharBoundaries(field.getLineOffset(field.scrollV - 1));
        var (gx, gy) = field.LocalToGlobal(box.x + box.width / 2, 2 + (box.y - first.y) + box.height / 2);
        h.Player.Click(gx, gy);
        Assert.That(opened, Is.EqualTo(new[] { url }));
    }

    /// <summary>onRClickMailSender on a kind-1 mail opens UIPopUpMenu (0x4e39) with flags 0x50 (block + report,
    /// uimaillistdialog.cpp:989-993); a system mail raises nothing.</summary>
    [Test]
    [GameData]
    public void SenderPopupOpensWithBlockAndReportItems()
    {
        var book = Book(M(1, 10, 5), M(101, 11, 5));
        var (h, c, _) = Load(book);
        var popup = new PopupMenuController { SelfCharacterId = 1 };
        var (_, pp) = src.Open(popup.Movie, r => r.Budget = 20_000_000);
        pp.StageW = 1280; pp.StageH = 720; pp.Translate = k => k.TrimStart('$');
        var ph = new UiHost(pp, popup, h.Model);
        Assert.That(ph.Load(), Is.True);
        c.SenderMenuRequested += (name, x, y) => popup.OpenForMailSender(x, y, name, h.Model.Player);

        c.OnCallback("onRClickMailSender", new object[] { "11", "sys", 50.0, 60.0 });
        Assert.That(popup.IsClosed, Is.True, "system mail does not open sender menu");

        c.OnCallback("onRClickMailSender", new object[] { "10", "s10", 50.0, 60.0 });
        Assert.That(popup.IsClosed, Is.False);
        Assert.That(popup.Target.Name, Is.EqualTo("s10"));
        Assert.That(popup.Items, Is.EqualTo(new[] { PopupMenuController.Block, PopupMenuController.Report }));
    }

    /// <summary>UIMailListDialog::OnBuyAd (@0x1419e8080, uimaillistdialog.cpp:1265-1351): merat gate on open and confirm,
    /// fixed currency-3 bill rows, claimable/open guards, and MailBuyAdRequest (mode 0xc) only when every check passes.</summary>
    [Test]
    [GameData]
    public void BuyAdChecksMeratBuildsBillAndSendsOnConfirm()
    {
        var adMail = new MailInfo
        {
            Kind = 200, Id = 55, Sender = "shop", Title = "ad", SentTime = 10, ExpireTime = 100_000,
            AdName = "Bundle", AdEnd = 5000, AdSold = 0,
        };
        var book = Book(adMail);
        var (h, c, sent) = Load(book);
        int anyItemId = ItemFunctionSweepTests.ItemIds(packs).First(id => tables.Items.Get(id) != null);
        adMail.Ads[0] = new MailAd(anyItemId, 1, 1, 0, 0, 300, 250);
        c.ServerTime = () => 1000;
        long merats = 100;
        int lackCount = 0;
        var bills = new List<MarketBillParam>();
        c.HasMerat = p => merats >= p;
        c.LackMerat = () => lackCount++;
        c.OpenMarketBill += bills.Add;
        sent.Clear();

        // Short of merat on open: triggers LackMerat, opens no bill, sends nothing
        c.OnCallback("onBuyAd", new object[] { "55" });
        Assert.That((lackCount, bills.Count, sent.Count), Is.EqualTo((1, 0, 0)));

        // Enough merat: opens fixed currency-3 bill with row details, sends nothing yet
        merats = 500;
        c.OnCallback("onBuyAd", new object[] { "55" });
        Assert.That((lackCount, bills.Count, sent.Count), Is.EqualTo((1, 1, 0)));
        var param = bills[0];
        Assert.That((param.Type, param.DialogId, param.Currency, param.Fixed, param.FixedPrice),
            Is.EqualTo((3, MailListController.UiId, 3, true, 250L)));
        Assert.That(param.Rows, Has.Count.EqualTo(1));
        Assert.That((param.Rows[0].ItemId, param.Rows[0].Price, param.Rows[0].PayType), Is.EqualTo((anyItemId, 250L, 3)));
        Assert.That(param.Rows[0].Icon, Is.Not.Empty);
        Assert.That(ShopController.FormatCurrencyName(tables, 3), Is.Not.Empty);
        Assert.That(ShopController.FormatCurrencyPrice(tables, false, 3, 250), Does.Contain("250"));

        // Confirm rejected if merat dropped before clicking Buy
        merats = 100;
        param.Buy(param, new Dictionary<int, long>());
        Assert.That((lackCount, sent.Count), Is.EqualTo((2, 0)));

        // Confirm rejected if ad was sold or expired
        merats = 500;
        adMail.AdSold = 1;
        param.Buy(param, new Dictionary<int, long>());
        Assert.That(sent, Is.Empty);
        adMail.AdSold = 0;
        adMail.AdEnd = 500;
        param.Buy(param, new Dictionary<int, long>());
        Assert.That(sent, Is.Empty);

        // Confirm succeeds when open, claimable, and funded -> sends MailBuyAdRequest(55)
        adMail.AdEnd = 5000;
        param.Buy(param, new Dictionary<int, long>());
        Assert.That(sent, Is.EqualTo(new IOutPacket[] { new MailBuyAdRequest(55) }));

        // Confirm rejected after mail dialog closes (tick close tween to unload)
        sent.Clear();
        c.Close();
        for (int i = 0; i < 300 && !c.IsClosed; i++) h.Player.Tick();
        Assert.That(c.IsClosed, Is.True);
        param.Buy(param, new Dictionary<int, long>());
        Assert.That(sent, Is.Empty);
    }

    /// <summary>Real right-click on MailInfoButton.m_sender in uimaillistdialog (EventString.RIGHT_CLICK ->
    /// MailListDialog.onRClickMailSender -> UIMailListDialog::vfunc_28, uimaillistdialog.cpp:976-995): opens UIPopUpMenu
    /// (0x4e39) with flags 0x50 (block + report) for both unread and read kind-1 mails, does nothing on system mails
    /// (kind 101), and MailPage.sender in m_contents has no right-click listener in the client movie.</summary>
    [Test]
    [GameData]
    public void RightClickSenderInMailListRowOpensPlayerPopup()
    {
        var readMail = M(1, 10, 5);
        readMail.ReadTime = 100;
        var unreadMail = M(1, 12, 5);
        var sysMail = M(101, 11, 5);
        var book = Book(readMail, unreadMail, sysMail);
        var (h, c, _) = Load(book);
        var popup = new PopupMenuController { SelfCharacterId = 1 };
        var (_, pp) = src.Open(popup.Movie, r => r.Budget = 20_000_000);
        pp.StageW = 1280; pp.StageH = 720; pp.Translate = k => k.TrimStart('$');
        var ph = new UiHost(pp, popup, h.Model);
        Assert.That(ph.Load(), Is.True);
        c.SenderMenuRequested += (name, x, y) => popup.OpenForMailSender(x, y, name, h.Model.Player);

        void RightClick(AsDisplayObject target)
        {
            var b = target.GetBounds(null);
            double cx = b.X + b.W * 0.5, cy = b.Y + b.H * 0.5;
            Assert.That(h.Player.HitTestShapes(cx, cy), Is.True);
            h.Player.MouseMove(cx, cy);
            h.Player.MouseButton(true, Ms2.Avm2.Flash.Player.RightButton);
            h.Player.MouseButton(false, Ms2.Avm2.Flash.Player.RightButton);
            for (int i = 0; i < 3; i++) h.Player.Tick();
        }

        // System mail tab (tab 0): right-clicking row 0 m_sender must not open the player popup (kind != 1)
        var list = h.Child("m_list");
        var sysRow = h.Invoke(list, "getRendererAt", 0) as AsDisplayObject;
        Assert.That(sysRow, Is.Not.Null);
        RightClick(h.Child("m_sender", sysRow) as AsDisplayObject);
        Assert.That(popup.IsClosed, Is.True, "system mail sender does not open player popup");

        // Switch to normal player mail tab (tab 1)
        var tabBar = h.Child("m_tab");
        var tab1 = h.Invoke(tabBar, "getButtonAt", 1) as AsDisplayObject;
        Assert.That(tab1, Is.Not.Null);
        var tb = tab1.GetBounds(null);
        h.Player.Click(tb.X + tb.W * 0.5, tb.Y + tb.H * 0.5);
        for (int i = 0; i < 5; i++) h.Player.Tick();

        // Both unread (row 0) and read (row 1) kind-1 mails open the sender popup with Block + Report
        foreach (var (rowIdx, expectedSender) in new[] { (0, "s12"), (1, "s10") })
        {
            popup.ClosePopup();
            var row = h.Invoke(list, "getRendererAt", rowIdx) as AsDisplayObject;
            Assert.That(row, Is.Not.Null, $"row {rowIdx}");
            RightClick(h.Child("m_sender", row) as AsDisplayObject);
            Assert.That(popup.IsClosed, Is.False, $"row {rowIdx} opens popup");
            Assert.That(popup.Target.Name, Is.EqualTo(expectedSender));
            Assert.That(popup.Items, Is.EqualTo(new[] { PopupMenuController.Block, PopupMenuController.Report }));
        }
    }
}
