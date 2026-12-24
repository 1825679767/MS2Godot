using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The npc talk window's reward slots on hover (needs MS2_DATA). The slot's rollOver asks GameDataModel.getSlotTooltip for its
/// binding; NotifyDragSlot::GetSlotTooltip (@0x142302860, notifydragslot.cpp:127) looks the name up in the binding table every
/// movie shares, and the ItemInfoSlot's ITooltip::vfunc_0 (@0x141415c90) fills the item tooltip, which the movie hands to the
/// tooltip movie (createTooltip).
/// </summary>
[NonParallelizable]   // sets UiHost.Tooltips, which every UiHost movie reads
[DataFixture]
public class TalkRewardTooltipTests
{
    sealed class RecordingTooltips : ITooltipMovie
    {
        public readonly List<(string Method, object[] Args)> Calls = new();
        public void Call(string method, object[] args) => Calls.Add((method, args));
    }

    [TearDown]
    public void Drop() => (UiHost.Tooltips, UiHost.TooltipPlace) = (null, null);

    /// <summary>The display object bound as <paramref name="binding"/> (the slot's own "binding" property).</summary>
    static AsDisplayObject Bound(UiHost h, string binding)
    {
        var queue = new Queue<AsDisplayObject>();
        foreach (var k in (h.Player.Stage as AsContainer).Children) queue.Enqueue(k);
        while (queue.Count > 0)
        {
            var d = queue.Dequeue();
            if (Rt.ToString(h.Get(d, "binding")) == binding) return d;
            if (d is AsContainer cc) foreach (var k in cc.Children) queue.Enqueue(k);
        }
        return null;
    }

    static bool Mentions(object v, string text) => v switch
    {
        string s => s == text,
        IDictionary<string, object> d => d.Values.Any(x => Mentions(x, text)),
        System.Collections.IEnumerable e => e.Cast<object>().Any(x => Mentions(x, text)),
        _ => false,
    };

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static GameTables Tables()
    {
        if (packs == null)
        {
            packs = TestData.Packs(DataSets.Dir());
            tables = GameTables.Shared(packs, "en");
        }
        return tables;
    }

    /// <summary>
    /// The whole list: NotifyDragSlot::GetSlotTooltip finds a slot by name in the one binding table, whichever movie asks, so
    /// every dialog answers a registered ItemInfoSlot it did not bind itself (the npc talk and quest rewards, mail, event and
    /// dungeon reward slots). Each controller with a parameterless constructor is given a host and a slot under a name no
    /// dialog binds, and must give that slot's item tooltip.
    /// </summary>
    [Test]
    [GameData]
    public void EveryDialogAnswersARegisteredItemSlotsTooltip()
    {
        var t = Tables();
        const int itemId = 20000028;
        if (t.Items.Get(itemId) == null) { Assert.Ignore("no item 20000028 in this data"); return; }
        string name = t.ItemName(itemId);
        var types = typeof(UiController).Assembly.GetTypes()
            .Where(x => typeof(UiController).IsAssignableFrom(x) && !x.IsAbstract && x.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(x => x.FullName, StringComparer.Ordinal).ToList();
        var silent = new List<string>();
        int asked = 0;
        foreach (var type in types)
        {
            UiController c;
            try { c = (UiController)Activator.CreateInstance(type); }
            catch (System.Reflection.TargetInvocationException) { continue; }
            var model = new UiModel(t) { HasLocalPlayer = true };
            _ = new UiHost(new Player(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = "test" }), c, model);
            const string key = "SlotTooltipWholeList_0";
            model.ItemSlots[key] = new ItemInfoSlot(key, Item.Create(t.Items, itemId, 1), 0, 0x11, 0x800);
            asked++;
            var tip = c.GetSlotTooltip(key);
            if (tip == null || !Equals(tip.TryGetValue("itemName", out var v) ? v : null, name)) silent.Add(type.Name);
        }
        TestContext.WriteLine($"{asked} dialogs asked, {silent.Count} silent");
        Assert.That(asked, Is.GreaterThan(100));
        Assert.That(silent, Is.Empty, "dialogs that give no tooltip for a registered item slot");
    }

    /// <summary>
    /// The talk's field model carries the player's name: a reward item whose tooltip text names the player ($MyPCName$, the
    /// value word ReplaceValueWords fills from the local player) shows that name in the talk window's reward tooltip. Neither
    /// data set has such an item text today, so the item's text is given here (tables of the test's own).
    /// </summary>
    [Test]
    [GameData]
    public void TalkRewardTooltipNamesThePlayer()
    {
        const int itemId = 20000028;
        if (Tables().Items.Get(itemId) == null) { Assert.Ignore("no item 20000028 in this data"); return; }
        var t = new GameTables(packs, "en");
        var texts = new string[ItemDescriptionTable.Tags.Length];
        texts[Array.IndexOf(ItemDescriptionTable.Tags, "tooltipDescription")] = "Made for $MyPCName$.";
        t.UseItemDescriptions(ItemDescriptionTable.Of(new() { [itemId] = texts }));
        const string me = "Rewardtester";
        var model = TalkCinematicController.FieldModel(t, me, 30, 10);
        var c = new TalkCinematicController();
        _ = new UiHost(new Player(new Runtime(), new System.Text.Json.Nodes.JsonObject { ["movie"] = "test" }), c, model);
        model.ItemSlots["TalkCinematic_0"] = new ItemInfoSlot("TalkCinematic_0", Item.Create(t.Items, itemId, 1), 0, 0x11, 0x800);
        var tip = c.GetSlotTooltip("TalkCinematic_0");
        Assert.That(tip, Is.Not.Null);
        Assert.That(tip.TryGetValue("itemDescription", out var d) ? d as string : null, Is.EqualTo("Made for " + me + "."));
    }

    /// <summary>GitHub issue #217: hovering a quest reward item on the talk window's complete page shows that item's tooltip.</summary>
    [Test]
    [GameData]
    public void HoveringATalkRewardItemShowsItsTooltip()
    {
        var tips = new RecordingTooltips();
        UiHost.Tooltips = tips;
        var (h, c, p, rt) = TalkCinematicTests.Load(new() { Script = "Well done.", QuestId = TalkCinematicTests.Quest }, 7, x =>
        {
            x.QuestOf = q => q == TalkCinematicTests.Quest ? new("A New Path", 10, "_epic") : null;
            x.QuestRewardOf = q => q == TalkCinematicTests.Quest ? TalkCinematicTests.NewPathReward() : null;
        });
        h.Model.HasLocalPlayer = true;
        for (int i = 0; i < 120 && !c.IsTalkComplete; i++) p.Tick();      // the reward panel comes in after the typing
        Assert.That(c.Model.ItemSlots["TalkCinematic_0"].Item.ItemId, Is.EqualTo(20000028));

        var direct = c.GetSlotTooltip("TalkCinematic_0");
        Assert.That(direct, Is.Not.Null, "the talk window answers its reward slot's tooltip");
        string name = c.Model.Tables.ItemName(20000028);
        Assert.That(direct["itemName"], Is.EqualTo(name), "the reward item's own tooltip");

        var slot = Bound(h, "TalkCinematic_0");
        Assert.That(slot, Is.Not.Null, "the reward slot bound TalkCinematic_0");
        h.Invoke(slot, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { "rollOver", true }));
        for (int i = 0; i < 30; i++) p.Tick();
        var created = tips.Calls.Where(x => string.Equals(x.Method, "createTooltip", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.That(created, Is.Not.Empty, "the hover asks the tooltip movie for a tooltip");
        Assert.That(created.Any(x => x.Args.Any(a => Mentions(a, name))), Is.True, "the created tooltip carries the reward item");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A touch screen draws the windows larger and elsewhere: the rectangle the tooltip stands beside goes to the tooltip
    /// movie's own units. Without that (a PC) it goes over as the movie gives it.</summary>
    [Test]
    [GameData]
    public void ATooltipStandsBesideAWindowDrawnElsewhere()
    {
        var tips = new RecordingTooltips();
        UiHost.Tooltips = tips;
        var (h, c, p, _) = TalkCinematicTests.Load(new() { Script = "Well done.", QuestId = TalkCinematicTests.Quest }, 7, x =>
        {
            x.QuestOf = q => q == TalkCinematicTests.Quest ? new("A New Path", 10, "_epic") : null;
            x.QuestRewardOf = q => q == TalkCinematicTests.Quest ? TalkCinematicTests.NewPathReward() : null;
        });
        h.Model.HasLocalPlayer = true;
        for (int i = 0; i < 120 && !c.IsTalkComplete; i++) p.Tick();
        var slot = Bound(h, "TalkCinematic_0");

        (double X, double Y, double W, double H) Owner()
        {
            tips.Calls.Clear();
            foreach (var type in new[] { "rollOut", "rollOver" })
            {
                h.Invoke(slot, "dispatchEvent", h.RT.Construct(h.RT.GetClass("flash.events.MouseEvent"), new object[] { type, true }));
                for (int i = 0; i < 30; i++) p.Tick();
            }
            var o = (IDictionary<string, object>)tips.Calls.Last(x => x.Method.Equals("createTooltip", StringComparison.OrdinalIgnoreCase)).Args[2];
            return (Rt.ToNumber(o["x"]), Rt.ToNumber(o["y"]), Rt.ToNumber(o["width"]), Rt.ToNumber(o["height"]));
        }

        var pc = Owner();
        Assert.That(pc.W * pc.H, Is.GreaterThan(0));
        UiHost.TooltipPlace = (host, x, y) => host == h ? (x * 2 + 10, y * 2 - 20) : (x, y);
        var phone = Owner();
        Assert.That(phone.X, Is.EqualTo(pc.X * 2 + 10).Within(1e-6));
        Assert.That(phone.Y, Is.EqualTo(pc.Y * 2 - 20).Within(1e-6));
        Assert.That((phone.W, phone.H), Is.EqualTo((pc.W * 2, pc.H * 2)));
    }

    static string Written(object v) => v switch
    {
        null => "null",
        AsObject o when o.DynamicKeys.Any() => "{" + string.Join(",", o.DynamicKeys.OrderBy(k => k, StringComparer.Ordinal).Select(k => k + "=" + Written(o.GetDynamic(k)))) + "}",
        string s => s,
        double d => Math.Round(d).ToString(System.Globalization.CultureInfo.InvariantCulture),
        KeyValuePair<string, object> k => k.Key + "=" + Written(k.Value),
        System.Collections.IEnumerable e => "[" + string.Join(",", e.Cast<object>().Select(Written)) + "]",
        _ => Written2(v),
    };
    static string Written2(object v) => v is IConvertible c ? Written(c.ToDouble(System.Globalization.CultureInfo.InvariantCulture)) : v.GetType().Name;

    /// <summary>The native window asks for the same tooltips, at the same places, as the original's reward slots under the same mouse.</summary>
    [Test]
    [GameData]
    public void TheNativeWindowAsksForTheSameTooltips()
    {
        string Hovered(bool native)
        {
            var tips = new RecordingTooltips();
            UiHost.Tooltips = tips;
            void Reward(TalkCinematicController x)
            {
                x.QuestOf = q => new("A New Path", 10, "_epic");
                x.QuestRewardOf = q => TalkCinematicTests.NewPathReward();
            }
            var page = new TalkCinematicController.TalkContent { Script = "Well done.", QuestId = TalkCinematicTests.Quest };
            UiHost h; Player p; TalkWindowHost n = null;
            if (native)
            {
                var c = TalkCinematicTests.NewController(page, 7);
                Reward(c);
                n = new TalkWindowHost(c);
                h = TalkCinematicTests.NewHost(p = n.Player, c);
                Assert.That(h.Load(), Is.True);
            }
            else (h, _, p, _) = TalkCinematicTests.Load(page, 7, Reward);
            h.Model.HasLocalPlayer = true;
            void Run(int frames) { for (int i = 0; i < frames; i++) { p.Tick(); n?.Advance(1 / 60.0); } }
            Run(200);
            var all = new List<string>();
            // the slot stands at 6,5 in the first item's place, 320 from the text beside amounts
            foreach (var (x, y) in new[] { (474 + 320 + 30, 942 + 58 + 30), (474 + 320 + 40, 942 + 58 + 35), (474 + 320 + 30, 900), (474 + 320 + 8, 942 + 58 + 8) })
            {
                tips.Calls.Clear();
                var (gx, gy) = ((AsDisplayObject)h.Entity).LocalToGlobal(x, y);
                p.MouseMove(gx, gy);
                Run(30);
                all.Add($"{x},{y}: " + string.Join(" ", tips.Calls.Select(k => k.Method + "(" + string.Join(", ", k.Args.Skip(1).Select(Written)) + ")")));      // the first is the tooltip's running number
            }
            return string.Join("\n", all);
        }
        string original = Hovered(false);
        Assert.That(original, Does.Contain("createTooltip").IgnoreCase);
        Assert.That(Hovered(true), Is.EqualTo(original));
    }
}
