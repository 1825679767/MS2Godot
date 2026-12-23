using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class MyInfoTests
{
    const long WeddingNow = 1_700_000_000;

    static WeddingProxyState Wedding(byte state) => new(9, state, WeddingNow - 86400, WeddingNow - 30 * 86400L,
        new WeddingPartner(2, 1, "Fixture", true), new WeddingPartner(3, 4, "Partner", true), 0, "", "", "", "", Array.Empty<WeddingLogEntry>());

    /// <summary>vfunc_106 and GetWeddingTooltip (uipcinfodialog.cpp:1403, :804) over the own proxy (MyPC::vfunc_125, mypc.cpp:2886):
    /// the ring's frame per state, hidden for 0 and 5, and the state's tooltip naming the other partner.</summary>
    [Test]
    [GameData]
    public void TheWeddingRingShowsTheStateAndNamesThePartner()
    {
        Packs();
        WeddingProxyState proxy = null;
        var (h, c, me, errors) = Load(null, me => new MyInfoController
        {
            Record = () => me.ToPcInfo(WeddingNow).SetWedding(proxy), StatPoints = me.StatPoints, ServerTime = () => WeddingNow,
        });
        var ring = h.Child("m_wedding");
        bool Shown() => Rt.ToBoolean(h.Get(ring, "visible"));
        Assert.That(Shown(), Is.False, "no wedding");
        string T(string key) => c.Model.Tables.Common(key) ?? "";
        string F(string key, params object[] a) => Ms2.Quest.ClientFormat.Format(T(key), a);
        var end = Ms2.Net.MsTime.LocalTm(WeddingNow + 6 * 86400);
        var expect = new (byte State, string Frame, string Text)[]
        {
            (1, "promise", F("s_wedding_state_promise", "Partner", F("s_common_year_month_day_hour", end.Year, end.Month, end.Day, end.Hour))),
            (2, "marriage", F("s_wedding_state_marriage", "Partner", 30)),
            (3, "coolingoff", F("s_wedding_state_coolingoff", "Partner")),
            (4, "coolingoff", F("s_wedding_state_coolingoff", "Partner")),
        };
        long now = 1000;
        foreach (var (state, frame, text) in expect)
        {
            proxy = Wedding(state);
            c.MarkChanged(now); c.Process(now); now += 1000;
            Assert.That(Shown(), Is.True, $"state {state}");
            Assert.That(Rt.ToString(h.Get(ring, "currentFrameLabel")), Is.EqualTo(frame));
            var tip = (h.Get(ring, "externalTooltipFunction") as AsFunction)?.Call(ring, Array.Empty<object>());
            Assert.That(tip, Is.Not.Null, "a tooltip");
            Assert.That(Rt.ToString(h.Get(tip, "tooltip")), Is.EqualTo("export_common_tooltip_tooltipText"));
            Assert.That(Rt.ToString(h.Get(tip, "text")), Is.EqualTo(text));
            Assert.That(text, Does.Not.Contain("{"), "every number is filled in");
            TestContext.WriteLine($"{state}: {text}");
        }
        proxy = Wedding(5);
        c.MarkChanged(now); c.Process(now);
        Assert.That(Shown(), Is.False, "state 5");
        Assert.That(errors, Is.Empty);
    }

    /// <summary>Another player's window: the names are the record's, the partner the one that is not its own name.</summary>
    [Test]
    [GameData]
    public void AnotherPlayersRingNamesTheirPartner()
    {
        Packs();
        var data = new PcDataPack { Record = new() { Name = "Second", Wedding = 2, WeddingName1 = "First", WeddingName2 = "Second", MarriageTime = WeddingNow - 5 * 86400 } };
        var remote = data.ToPcInfo();
        var req = new PcInfoRequests { FormatBuddy = _ => "" };
        var (_, c, _, _) = Load(null, _ => new MyInfoController { PcInfoDialog = true, Requests = req, Record = () => remote, ServerTime = () => WeddingNow });
        Assert.That(c.WeddingTooltipText(), Is.EqualTo(Ms2.Quest.ClientFormat.Format(c.Model.Tables.Common("s_wedding_state_marriage") ?? "", "First", 5)));
    }

    static Dictionary<string, string> Looks(AsDisplayObject root)
    {
        var r = new Dictionary<string, string>();
        void Walk(AsDisplayObject o, string path)
        {
            r[path] = $"{o.IsVisible} {(o as AsMovieClip)?.currentFrame} {o.Color}";
            if (o is not AsContainer k) return;
            for (int i = 0; i < k.numChildren; i++) if (k.getChildAt(i) is { } ch) Walk(ch, path + "/" + i + ":" + ch.name);
        }
        Walk(root, "");
        return r;
    }

    /// <summary>vfunc_dl_3 / vfunc_dl_4 (uimyinfodialog.cpp:614-644): a bag item's drag lights the equip slot it fits (the item
    /// model's first slot name), a gem's drag gives "gem", and the end puts every slot back.</summary>
    [Test]
    [GameData]
    public void DraggingABagItemLightsTheSlotItFits()
    {
        Packs();
        var (h, c, _, errors) = Load();
        var root = (AsDisplayObject)h.Entity;
        Item Of(int id) => Item.Create(c.Model.Tables.Items, id, 1);
        var top = Of(11400021);
        Assert.That(c.DragKind(top), Is.EqualTo("CL"));
        Assert.That(c.DragKind(Of(70200001)), Is.EqualTo("gem"));
        // what moves in the window by itself does not count
        var before = Looks(root);
        var moving = new HashSet<string>();
        for (int i = 0; i < 5; i++)
        {
            h.Player.Tick();
            foreach (var (k, look) in Looks(root)) if (!before.TryGetValue(k, out var b) || b != look) moving.Add(k);
        }
        before = Looks(root);
        c.OnInventoryDragStart(top);
        h.Player.Tick();
        var during = Looks(root);
        var changed = during.Where(k => !moving.Contains(k.Key) && (!before.TryGetValue(k.Key, out var b) || b != k.Value)).Select(k => k.Key).ToList();
        foreach (var s in changed.Take(20)) TestContext.WriteLine($"{s} {before.GetValueOrDefault(s)} -> {during[s]}");
        Assert.That(changed.Select(k => string.Join('/', k.Split('/').Take(3))).Distinct().Count(), Is.EqualTo(1), "one slot is lit");
        c.OnInventoryDragEnd();
        for (int i = 0; i < 3; i++) h.Player.Tick();
        var after = Looks(root);
        Assert.That(changed.Where(k => after.TryGetValue(k, out var a) && a == during[k]), Is.Empty, "no slot stays lit after the end");
        Assert.That(errors, Is.Empty);
    }
}
