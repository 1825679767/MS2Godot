using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Mushking Royale skin window UIMapleSurvivalSkinDialog (0x4fc3, movie uimaplesurvivalskindialog) as
/// <see cref="MapleSurvivalSkinDialogController"/> (the restored client's maplesurvivalskindialog.cpp): the category bar on the
/// slot of the pass window's "+", the owned unexpired skins of the category, put on and take off (mode 8) with their refusal lines,
/// the tooltip text and the skin name and description string tables.
/// </summary>
[DataFixture]
public class MapleSurvivalSkinDialogTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet Packs, MovieSource Src) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    static readonly string[] CategoryTypes = { "effectTail", "riding", "gliding" };
    static readonly DateTime Now = new(2020, 6, 1, 12, 0, 0, DateTimeKind.Utc);
    static long NowUnix => new DateTimeOffset(Now).ToUnixTimeSeconds();

    sealed class Rig
    {
        public UiHost Host;
        public MapleSurvivalSkinDialogController C;
        public MapleSurvivalManager M;
        public UiModel Model;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<string> Notices = new();
        /// <summary>The avatar calls in order: (-1, 0) the tail stop, else (category, value1) a preview.</summary>
        public readonly List<(int Cat, int Value)> Previews = new();
        public bool TableGone;
        public object Find(string n, object parent = null) => Host.Child(n, parent);
        public void Click(object button) => Host.Invoke(button, "dispatchEvent", Host.RT.Construct(Host.RT.GetClass("scaleform.clik.events.ButtonEvent"), new object[] { "buttonClick" }));
        public byte[][] SentBytes => Sent.Select(Bytes).ToArray();
        public string Common(string k) => Model.Tables.Common(k) ?? "";
        public object Items => Find("m_items");
        public object Provider => Host.Get(Items, "dataProvider");
        public int RowCount => Rt.ToInt32(Host.Get(Provider, "length"));
        public object RowAt(int i) => Host.Invoke(Provider, "requestItemAt", i);
        /// <summary>A row pick: the tile list takes the index at its next validation (TileList.updateSelectedIndex).</summary>
        public void Pick(int i) { Host.Set(Items, "selectedIndex", i); Host.Invoke(Items, "validateNow"); }
    }

    /// <summary>The table's skins of a category, in id order.</summary>
    static int[] SkinsOf(MapleSurvivalTable t, int cat) =>
        t.Skins.Values.Where(s => s.Type == CategoryTypes[cat]).Select(s => s.Id).OrderBy(i => i).ToArray();

    static Rig Open(int slot, IReadOnlyList<SurvivalMedalType> medals = null, bool localPlayer = true)
    {
        var (packs, src) = Data();
        var r = new Rig();
        r.Model = new UiModel(GameTables.Shared(packs, "en")) { ServerTime = () => Now };
        r.M = new MapleSurvivalManager { Send = r.Sent.Add, CommonByKey = r.Common, NowMsec = () => NowUnix * 1000, Throttle = new PacketThrottle() };
        if (medals != null) r.M.Apply(new SurvivalPacket(SurvivalPacket.LoadMedalsMode) { Medals = medals });
        var c = r.C = new MapleSurvivalSkinDialogController(r.M)
        {
            CommonByKey = r.Common,
            SystemNotice = r.Notices.Add,
            Table = () => r.TableGone ? null : r.Model.Tables.MapleSurvival,
            SkinName = r.Model.Tables.MapleSurvivalSkinName,
            SkinDescription = r.Model.Tables.MapleSurvivalSkinDescription,
            HasLocalPlayer = () => localPlayer,
            PreviewSkin = (cat, v) => r.Previews.Add((cat, v)),
            StopTail = () => r.Previews.Add((-1, 0)),
        };
        c.SetSlot(slot);
        var (rt, p) = src.Open(c.Movie, x => x.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        r.Host = new UiHost(p, c, r.Model);
        Assert.That(r.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty);
        return r;
    }

    /// <summary>Three slots: the given category owns the given skins (expiry each) with one equipped; the others own nothing.</summary>
    static SurvivalMedalType[] Medals(int cat, int equipped, params (int Id, long Expiry)[] owned)
    {
        var list = new SurvivalMedalType[3];
        for (int i = 0; i < 3; i++)
            list[i] = i == cat ? new(equipped, owned.Select(o => new SurvivalMedal(o.Id, o.Expiry)).ToArray()) : new(0, Array.Empty<SurvivalMedal>());
        return list;
    }

    [Test]
    [GameData]
    public void TheWindowOpensOnThePlusSlotWithTheThreeCategoriesAndAnAvatar()
    {
        var r = Open(1);
        var bar = r.Find("m_category");
        Assert.That(bar, Is.Not.Null);
        Assert.That(Rt.ToInt32(r.Host.Get(bar, "selectedIndex")), Is.EqualTo(1));
        Assert.That(r.C.SelectedCategory(), Is.EqualTo(1));
        var dp = r.Host.Get(bar, "dataProvider");
        Assert.That(Rt.ToInt32(r.Host.Get(dp, "length")), Is.EqualTo(3));
        // the three names are stringcommon rows of feature SurvivalContents03: the common table keeps them only while that feature
        // is on in the data (CommonString::LoadCommon's row check), so a data set with it off shows three unnamed tabs
        bool named = FeatureElements.IsAvailable(Data().Packs, "", "SurvivalContents03");
        for (int i = 0; i < 3; i++)
        {
            string label = Rt.ToString(r.Host.Get(r.Host.Invoke(dp, "requestItemAt", i), "label"));
            Assert.That(label, Is.EqualTo(r.Common("s_maple_survival_ui_skin_category" + (i + 1))));
            Assert.That(label != "", Is.EqualTo(named), $"category {i}: a name exactly while the feature is on");
        }
        Assert.That(r.C.Avatar, Is.Not.Null, "the preview avatar is made at load");
        Assert.That(Open(0, localPlayer: false).C.Avatar, Is.Null, "no local player: no avatar");
        // the "+" of another slot on the open window moves the bar
        r.C.SetSlot(2);
        Assert.That(Rt.ToInt32(r.Host.Get(bar, "selectedIndex")), Is.EqualTo(2));
    }

    [Test]
    [GameData]
    public void TheListShowsTheOwnedUnexpiredSkinsOfTheCategoryWithTheEquippedOneActive()
    {
        var (packs, _) = Data();
        var t = GameTables.Shared(packs, "en").MapleSurvival;
        for (int cat = 0; cat < 3; cat++)
        {
            var skins = SkinsOf(t, cat);
            if (skins.Length < 2)
            {
                // KMS2_DEV has no skin table: an owned id the table lacks is no row
                var none = Open(cat, Medals(cat, 0, (cat * 1000 + 1, long.MaxValue)));
                Assert.That((none.RowCount, none.C.Ids.Count), Is.EqualTo((0, 0)));
                continue;
            }
            int a = skins[0], b = skins[1];
            var r = Open(cat, Medals(cat, b, (a, NowUnix + 3600), (b, long.MaxValue), (skins.Length > 2 ? skins[2] : a, NowUnix - 1), (9_999_999, long.MaxValue)));
            Assert.That(r.C.Ids, Is.EqualTo(new[] { a, b }), $"category {cat}: the expired and unknown skins are left out");
            Assert.That(r.RowCount, Is.EqualTo(2));
            var row0 = r.RowAt(0);
            Assert.That(Rt.ToInt32(r.Host.Get(row0, "id")), Is.EqualTo(a));
            Assert.That(Rt.ToString(r.Host.Get(row0, "expireDate")), Is.EqualTo((NowUnix + 3600).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(Rt.ToString(r.Host.Get(row0, "imagePath")), Is.EqualTo(t.Skins[a].ImagePath));
            Assert.That(Rt.ToBoolean(r.Host.Get(row0, "active")), Is.False);
            Assert.That(Rt.ToBoolean(r.Host.Get(r.RowAt(1), "active")), Is.True);
            Assert.That(Rt.ToInt32(r.Host.Get(r.Items, "selectedIndex")), Is.EqualTo(-1));
            // a pick stops the tail, then previews the skin's value1 on the avatar
            r.Pick(0);
            Assert.That(r.Previews, Is.EqualTo(new[] { (-1, 0), (cat, t.Skins[a].Value1) }));
            // the stop comes before the skin lookup: a skin the table no longer has still stops the tail, and shows nothing
            r.Previews.Clear();
            r.TableGone = true;
            r.Pick(1);
            Assert.That(r.Previews, Is.EqualTo(new[] { (-1, 0) }));
            r.TableGone = false;
            // another category: that slot owns nothing
            r.Host.Set(r.Find("m_category"), "selectedIndex", (cat + 1) % 3);
            Assert.That((r.C.Slot, r.RowCount), Is.EqualTo(((cat + 1) % 3, 0)));
        }
    }

    [Test]
    [GameData]
    public void OkPutsTheSkinOnAndCancelTakesItOffWithTheClientsRefusals()
    {
        var (packs, _) = Data();
        var t = GameTables.Shared(packs, "en").MapleSurvival;
        var skins = SkinsOf(t, 1);
        if (skins.Length < 2) { Assert.That(t.Skins, Is.Empty, "a skin table without two mounts"); return; }
        int a = skins[0], b = skins[1];
        var r = Open(1, Medals(1, 0, (a, long.MaxValue), (b, NowUnix + 5)));
        // nothing picked; nothing on
        r.Click(r.Find("m_okButton"));
        r.Click(r.Find("m_cancelButton"));
        Assert.That(r.Notices, Is.EqualTo(new[] { r.Common("s_maple_survival_ui_skin_err_no_select_item"), r.Common("s_maple_survival_ui_skin_err_not_puton") }));
        Assert.That(r.Sent, Is.Empty);
        // put on: mode 8, the slot, the skin
        r.Pick(0);
        r.Click(r.Find("m_okButton"));
        var id = BitConverter.GetBytes(a);
        Assert.That(r.SentBytes, Is.EqualTo(new[] { new byte[] { 0x08, 0x01, id[0], id[1], id[2], id[3] } }));
        // the server's answer marks it on; ok again refuses, cancel takes it off (skin 0)
        r.M.Apply(new SurvivalPacket(SurvivalPacket.MedalEquippedMode) { Slot = 1, MedalId = a });
        r.C.RefreshSkins();
        r.Host.Invoke(r.Items, "validateNow");      // the next frame applies the cleared pick
        r.Pick(0);
        r.Sent.Clear(); r.Notices.Clear();
        r.Click(r.Find("m_okButton"));
        Assert.That(r.Notices, Is.EqualTo(new[] { r.Common("s_maple_survival_ui_skin_err_already_puton") }));
        r.Click(r.Find("m_cancelButton"));
        Assert.That(r.SentBytes, Is.EqualTo(new[] { new byte[] { 0x08, 0x01, 0, 0, 0, 0 } }));
        // a skin that expires while the window is open refuses the put on
        r.Model.ServerTime = () => Now.AddSeconds(10);
        r.Sent.Clear(); r.Notices.Clear();
        r.Pick(1);
        r.C.OnOk();
        Assert.That((r.Sent.Count, r.Notices), Is.EqualTo((0, new[] { r.Common("s_item_err_puton_expired") })));
    }

    [Test]
    [GameData]
    public void TheTooltipNamesTheSkinAndItsEndTime()
    {
        var (packs, _) = Data();
        var tables = GameTables.Shared(packs, "en");
        var t = tables.MapleSurvival;
        var r = Open(0);
        int id = t.Skins.Count > 0 ? t.Skins.Keys.Min() : 20900001;
        string head = r.Common("s_maple_survival_ui_skin_tooltip").Replace("\\n", "\n")
            .Replace("{0}", tables.MapleSurvivalSkinName(id)).Replace("{1}", tables.MapleSurvivalSkinDescription(id));
        Assert.That(r.C.TooltipText(id, long.MaxValue), Is.EqualTo(head), "a skin that never expires has no end line");
        long end = new DateTimeOffset(2020, 6, 2, 9, 5, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var d = UgcReserveDate.FromUnixSeconds(end, 0);
        string Fill(string key) => r.Common(key).Replace("\\n", "\n")
            .Replace("{0}", d.Year.ToString()).Replace("{1:02d}", d.Month.ToString("00")).Replace("{1}", d.Month.ToString())
            .Replace("{2:02d}", d.Day.ToString("00")).Replace("{2}", d.Day.ToString())
            .Replace("{3:02d}", d.Hour.ToString("00")).Replace("{3}", d.Hour.ToString())
            .Replace("{4:02d}", d.Minute.ToString("00")).Replace("{4}", d.Minute.ToString());
        Assert.That(r.C.TooltipText(id, end), Is.EqualTo(head + "\n" + Fill("s_item_end_time")));
        Assert.That(r.C.TooltipText(id, NowUnix - 60), Does.EndWith("\n" + FillAt(r, NowUnix - 60)));
        // the movie's row object reaches the tooltip
        var row = r.Host.Obj(("id", id), ("expireDate", long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.That(r.C.GetTooltip(new object[] { row }) != null, Is.EqualTo(head.Length > 0), "a tooltip wherever the text has words");
        Assert.That(r.C.GetTooltip(new object[] { null }), Is.Null);
    }

    [Test]
    [GameData]
    public void TheLastSecondIsNotYetExpiredOnTheGlobalClient()
    {
        var r = Open(0);
        int id = r.Model.Tables.MapleSurvival.Skins.Keys.DefaultIfEmpty(20900001).Min();
        string expired = "\n" + FillAt(r, NowUnix);
        if (r.Common("s_item_end_time") == r.Common("s_item_end_time_expired")) Assert.Ignore("one text for both");
        Assert.That(r.C.TooltipText(id, NowUnix), Does.EndWith(expired));
        r.M.Gms2 = () => true;
        Assert.That(r.C.TooltipText(id, NowUnix), Does.Not.EndWith(expired));
        Assert.That(r.C.TooltipText(id, NowUnix - 1), Does.EndWith("\n" + FillAt(r, NowUnix - 1)));
    }

    [Test]
    [GameData]
    public void TheGlobalWindowForgetsItsCategoryAndClosesWithoutItsParts([Values] bool gms2)
    {
        var r = Open(2);
        r.M.Gms2 = () => gms2;
        r.Host.Set(r.Host.Entity, "m_okButton", null);
        Assert.That(r.Find("m_okButton"), Is.Null);
        r.C.OnLoadComplete();
        Assert.That((r.C.IsClosed, r.C.Slot), Is.EqualTo((gms2, gms2 ? 0 : 2)));
    }

    static string FillAt(Rig r, long unix)
    {
        var d = UgcReserveDate.FromUnixSeconds(unix, 0);
        int[] a = { d.Year, d.Month, d.Day, d.Hour, d.Minute };
        string s = r.Common("s_item_end_time_expired").Replace("\\n", "\n");
        for (int i = 0; i < a.Length; i++) s = s.Replace("{" + i + "}", a[i].ToString()).Replace("{" + i + ":02d}", a[i].ToString("00"));
        return s;
    }

    [Test]
    [GameData]
    public void TheSkinNameAndDescriptionTablesHaveTheTablesSkins()
    {
        var (packs, _) = Data();
        var tables = GameTables.Shared(packs, "en");
        var t = tables.MapleSurvival;
        if (t.Skins.Count == 0)
        {
            Assert.That(packs.Exists("Xml", "table/maplesurvivalskininfo.xml") || packs.Exists("Xml", "table/na/maplesurvivalskininfo.xml"), Is.False,
                "skins load wherever the table is");
            return;
        }
        foreach (var id in t.Skins.Keys)
        {
            Assert.That(tables.MapleSurvivalSkinName(id), Is.Not.Empty, $"skin {id} name");
            Assert.That(tables.MapleSurvivalSkinDescription(id), Is.Not.Empty, $"skin {id} description");
        }
    }

    [Test]
    public void TheEquipSkinSendIsModeEightSlotAndSkin()
    {
        Assert.That(Bytes(new MapleSurvivalEquipSkin(2, 20920001)), Is.EqualTo(new byte[] { 0x08, 0x02, 0xC1, 0x36, 0x3F, 0x01 }));
        Assert.That(new MapleSurvivalEquipSkin(0, 0).Op, Is.EqualTo(Outbound.MapleSurvival));
    }

    [Test]
    [GameData]
    public void MedalsStayAsTheyAreOnAGlobalSurvivalField()
    {
        var (packs, _) = Data();
        var skins = SkinsOf(GameTables.Shared(packs, "en").MapleSurvival, 1);
        if (skins.Length == 0) Assert.Ignore("the data has no mount medals");
        var r = Open(1, Medals(1, skins[0], (skins[0], long.MaxValue)));
        r.M.OnSurvivalField = () => true;
        r.C.OnCancel();
        Assert.That(r.Sent, Has.Count.EqualTo(1), "the Korean version leaves it to the server");
        r.Sent.Clear();
        r.M.Gms2 = () => true;
        r.C.OnCancel();
        Assert.That(r.Sent, Is.Empty);
        Assert.That(r.Notices.Last(), Is.EqualTo(r.Common("s_maple_survival_ui_skin_err_not_here")));
    }
}
